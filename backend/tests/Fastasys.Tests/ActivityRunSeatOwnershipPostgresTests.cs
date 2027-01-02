using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.Modules.Activities.Runs;
using ActivitiesDbContext = Fastasys.Modules.Activities.Persistence.ActivitiesDbContext;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;

namespace Fastasys.Tests;

public sealed class ActivityRunSeatOwnershipPostgresTests
{
    private sealed record Actor(int? Id) : IAuditRequest
    {
        int? IAuditRequest.Actor => Id;
    }

    [PostgresFact]
    public async Task AdoptionAndSharedSeatWritesPreserveKeysAndAuditRollback()
    {
        const string previousOwnership = "20261228184340_TransferActivityWishOwnership";
        const string previousModule = "20261228184342_AdoptExistingActivityWishes";
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var host = new FastasysDbContext(database.Options);
        var legacy = host.GetService<IMigrator>();
        await legacy.MigrateAsync(previousOwnership, ct);
        var start = new DateTime(2027, 3, 25, 8, 0, 0, DateTimeKind.Utc);
        var run = new Run
        {
            Schedule = new Schedule { ActivityId = await PostgresTestDatabase.InsertLegacyActivityAsync(host, "Legacy activity", ct), StartTime = start, EndTime = start.AddHours(1) },
            Room = new Room { Name = "Legacy room" },
            Number = 7,
        };
        var first = new Participant { FirstName = "First" };
        var second = new Participant { FirstName = "Second" };
        run.Seats.Add(new RunSeat { Participant = first, SeatNumber = 2, Role = RunSeatRole.Player });
        host.AddRange(run, second);
        await host.SaveChangesAsync(ct);
        var identities = await Identities();

        var actor = new Actor(17);
        await using var owner = new ActivitiesDbContext(database.ActivitiesOptions, actor);
        var module = owner.GetService<IMigrator>();
        await module.MigrateAsync(previousModule, ct);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => owner.Database.MigrateAsync(ct));
        await legacy.MigrateAsync(cancellationToken: ct);
        await owner.Database.MigrateAsync(ct);
        Assert.False(owner.Database.HasPendingModelChanges());
        Assert.False(host.Database.HasPendingModelChanges());
        Assert.Equal(identities, await Identities());

        var writes = new ActivityRunWrites(owner, actor);
        await using (var transaction = await host.Database.BeginTransactionAsync(ct))
        {
            await writes.ApplySeatsAsync([], [new(run.Id, 2, first.Id, RunSeatRole.GameMaster)],
                [new(run.Id, 1, second.Id, RunSeatRole.Player)], transaction.GetDbTransaction(), ct);
            Assert.Equal(2, await host.RunSeats.CountAsync(ct));
            Assert.Contains(await host.AuditEntries.AsNoTracking().ToListAsync(ct), row => row.TargetType == "teamSeat" && row.Action == "update"
                && row.ChangedFields != null && row.ChangedFields.Contains("role"));
            await transaction.RollbackAsync(ct);
        }
        Assert.Equal(RunSeatRole.Player, (await host.RunSeats.AsNoTracking().SingleAsync(ct)).Role);
        Assert.Empty(await host.AuditEntries.AsNoTracking().ToListAsync(ct));
        await using (var transaction = await host.Database.BeginTransactionAsync(ct))
        {
            await writes.RemoveParticipantAsync(first.Id, transaction.GetDbTransaction(), ct);
            Assert.Empty(await host.RunSeats.AsNoTracking().ToListAsync(ct));
            await transaction.RollbackAsync(ct);
        }
        Assert.Equal(2, (await host.RunSeats.AsNoTracking().SingleAsync(ct)).SeatNumber);
        await module.MigrateAsync(previousModule, ct);
        await legacy.MigrateAsync(previousOwnership, ct);
        Assert.Equal(identities, await Identities());
        Assert.Equal(7, (await host.Runs.AsNoTracking().SingleAsync(ct)).Number);
        Assert.Equal(first.Id, (await host.RunSeats.AsNoTracking().SingleAsync(ct)).ParticipantId);

        Task<long[]> Identities() => host.Database.SqlQueryRaw<long>(
            """SELECT oid::bigint AS "Value" FROM pg_class WHERE relname IN ('runs','run_seats') ORDER BY relname""").ToArrayAsync(ct);
    }
}
