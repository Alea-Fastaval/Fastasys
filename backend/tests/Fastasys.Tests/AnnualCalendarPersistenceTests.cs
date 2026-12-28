using Fastasys.ApiService.Data;
using Fastasys.Modules.AnnualCalendar.Contracts;
using Fastasys.Modules.AnnualCalendar.Entries;
using Fastasys.Modules.AnnualCalendar.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.Tests;

public sealed class AnnualCalendarPersistenceTests
{
    [PostgresFact]
    public async Task OwnershipTransferAndRollbackPreserveTableIdentityRowsAndSequence()
    {
        const string previous = "20261228004107_HeroStaffingRequests";
        const string transfer = "20261228124823_TransferAnnualCalendarOwnership";
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var legacy = new FastasysDbContext(database.Options);
        await legacy.GetService<IMigrator>().MigrateAsync(previous, ct);
        await using var module = new AnnualCalendarDbContext(database.CalendarOptions);
        var row = new AnnualCalendarEntry
        {
            Year = 2027,
            TitleDa = "Eksisterende",
            Category = "deadline",
            StartDate = new DateOnly(2027, 2, 1),
            IsPublic = true,
            Stamp = Guid.NewGuid(),
        };
        module.AnnualCalendarEntries.Add(row);
        await module.SaveChangesAsync(ct);
        var table = await TableId();

        // The module must never adopt the table ahead of the legacy migration stream.
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => module.Database.MigrateAsync(ct));
        Assert.Empty(await module.Database.GetAppliedMigrationsAsync(ct));

        await legacy.Database.MigrateAsync(ct);
        Assert.Contains(transfer, await legacy.Database.GetAppliedMigrationsAsync(ct));
        await module.Database.MigrateAsync(ct);
        Assert.Single(await module.Database.GetAppliedMigrationsAsync(ct));
        Assert.DoesNotContain(await legacy.Database.GetAppliedMigrationsAsync(ct),
            id => id.EndsWith("_AdoptExistingAnnualCalendar", StringComparison.Ordinal));
        Assert.False(legacy.Database.HasPendingModelChanges());
        Assert.False(module.Database.HasPendingModelChanges());
        await AssertPreserved();

        // Rolling the module baseline and then ownership marker back must not change the original table.
        await module.GetService<IMigrator>().MigrateAsync("0", ct);
        await legacy.GetService<IMigrator>().MigrateAsync(previous, ct);
        await AssertPreserved();

        await legacy.Database.MigrateAsync(ct);
        await module.Database.MigrateAsync(ct);
        await module.Database.MigrateAsync(ct); // re-running deploy is safe
        await AssertPreserved();
        var next = await new CalendarEntries(module).SaveAsync(null, Input("Ny"), 2027, true, ct);
        Assert.Equal(CalendarWriteStatus.Saved, next.Status);
        Assert.True(next.Entry!.Id > row.Id);

        Task<long> TableId() => legacy.Database.SqlQueryRaw<long>(
            """SELECT 'annual_calendar_entries'::regclass::oid::bigint AS "Value" """).SingleAsync(ct);

        async Task AssertPreserved()
        {
            Assert.Equal(table, await TableId());
            var stored = await module.AnnualCalendarEntries.AsNoTracking().SingleAsync(ct);
            Assert.Equal(row.Id, stored.Id);
            Assert.Equal(row.TitleDa, stored.TitleDa);
            Assert.Equal(row.Stamp, stored.Stamp);
            Assert.True(stored.IsPublic);
        }
    }

    [PostgresFact]
    public async Task ConcurrentEditsWithTheSameStampAllowExactlyOneCommit()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(ct);
        await using var seed = new AnnualCalendarDbContext(database.CalendarOptions);
        var created = await new CalendarEntries(seed).SaveAsync(null, Input("Original"), 2027, true, ct);
        var original = Assert.IsType<AnnualCalendarEntryDto>(created.Entry);

        var gate = new TwoSavesGate();
        var options = new DbContextOptionsBuilder<AnnualCalendarDbContext>(database.CalendarOptions)
            .AddInterceptors(gate).Options;
        await using var first = new AnnualCalendarDbContext(options);
        await using var second = new AnnualCalendarDbContext(options);
        var outcomes = await Task.WhenAll(
            new CalendarEntries(first).SaveAsync(original.Id, Input("Første") with { Stamp = original.Stamp }, 2027, true, ct),
            new CalendarEntries(second).SaveAsync(original.Id, Input("Anden") with { Stamp = original.Stamp }, 2027, true, ct));
        var winner = Assert.Single(outcomes, outcome => outcome.Status == CalendarWriteStatus.Saved);
        Assert.Single(outcomes, outcome => outcome.Status == CalendarWriteStatus.Conflict);
        var stored = Assert.Single(await new CalendarEntries(seed).ListAsync(2027, ct));
        Assert.Equal(winner.Entry, stored);
        Assert.NotEqual(original.Stamp, stored.Stamp);
    }

    private static AnnualCalendarInput Input(string title) =>
        new(2027, title, null, null, null, "deadline", new DateOnly(2027, 2, 1), null, null, true);

    private sealed class TwoSavesGate : SaveChangesInterceptor
    {
        private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int arrived;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref arrived) == 2) release.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
            return result;
        }
    }
}
