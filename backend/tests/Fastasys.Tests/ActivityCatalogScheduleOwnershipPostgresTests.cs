using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Activities.Catalog;
using Fastasys.Modules.Activities.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Activity = Fastasys.ApiService.Data.Entities.Activity;
using Schedule = Fastasys.ApiService.Data.Entities.Schedule;
using ScheduleBlock = Fastasys.ApiService.Data.Entities.ScheduleBlock;

namespace Fastasys.Tests;

public sealed class ActivityCatalogScheduleOwnershipPostgresTests
{
    private sealed record Actor(int? ActorId) : IAuditRequest
    {
        int? IAuditRequest.Actor => ActorId;
    }

    [PostgresFact]
    public async Task AdoptionAndRollbackPreserveSchedulesAndSharedTransactionAudit()
    {
        const string previousOwnership = "20261228182045_TransferActivityArtworkSettingsOwnership";
        const string firstModule = "20261228182047_AdoptExistingActivityArtworkSettings";
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var host = new FastasysDbContext(database.Options);
        var legacy = host.GetService<IMigrator>();
        await legacy.MigrateAsync(previousOwnership, ct);
        var identities = await Identities();
        Assert.Equal(3, identities.Length);
        var start = new DateTime(2027, 3, 25, 8, 0, 0, DateTimeKind.Utc);
        var room = new Room { Name = "Legacy room" };
        var activity = new Activity { Title = "Legacy activity" };
        var schedule = new Schedule { Activity = activity, StartTime = start, EndTime = start.AddHours(2), Room = room };
        schedule.AdditionalBlocks.Add(new ScheduleBlock { StartTime = start.AddHours(3), EndTime = start.AddHours(4), Room = room });
        host.Add(schedule);
        await host.SaveChangesAsync(ct);
        var originalBlock = Assert.Single(schedule.AdditionalBlocks).Id;

        var actor = new Actor(17);
        await using var owner = new ActivitiesDbContext(database.ActivitiesOptions, actor);
        var module = owner.GetService<IMigrator>();
        await module.MigrateAsync(firstModule, ct);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => owner.Database.MigrateAsync(ct));
        await legacy.MigrateAsync(cancellationToken: ct);
        await owner.Database.MigrateAsync(ct);
        Assert.False(owner.Database.HasPendingModelChanges());
        Assert.False(host.Database.HasPendingModelChanges());
        Assert.Equal(identities, await Identities());
        var catalog = new ActivityCatalogOperations(owner);
        Assert.Equal("Legacy activity", (await catalog.GetAsync(activity.Id, true))!.Title);
        var writes = new ActivityScheduleOperations(owner, actor);
        var draft = new ScheduleDraft(start, start.AddHours(2), room.Id, null, null);
        await using (var transaction = await host.Database.BeginTransactionAsync(ct))
        {
            await writes.SetCancellationAsync(schedule.Id, true, transaction.GetDbTransaction(), ct);
            await writes.UpdateAsync(schedule.Id, draft, [new(start.AddHours(3), start.AddHours(5), room.Id)], transaction.GetDbTransaction(), ct);
            Assert.NotNull(await host.Schedules.AsNoTracking().Where(s => s.Id == schedule.Id).Select(s => s.CancelledAt).SingleAsync(ct));
            Assert.Contains(await host.AuditEntries.AsNoTracking().ToListAsync(ct), row => row.Action == "scheduleStatus" && row.TargetId == schedule.Id.ToString());
            await transaction.RollbackAsync(ct);
        }
        Assert.Null(await host.Schedules.AsNoTracking().Where(s => s.Id == schedule.Id).Select(s => s.CancelledAt).SingleAsync(ct));
        Assert.Empty(await host.AuditEntries.AsNoTracking().ToListAsync(ct));
        Assert.Equal(start.AddHours(4), (await host.ScheduleBlocks.AsNoTracking().SingleAsync(ct)).EndTime);

        await using (var transaction = await host.Database.BeginTransactionAsync(ct))
        {
            await writes.UpdateAsync(schedule.Id, draft, [new(start.AddHours(3), start.AddHours(5), room.Id)], transaction.GetDbTransaction(), ct);
            await transaction.CommitAsync(ct);
        }
        var block = await host.ScheduleBlocks.AsNoTracking().SingleAsync(ct);
        Assert.Equal(originalBlock, block.Id);
        Assert.Equal(start.AddHours(5), block.EndTime);
        Assert.Equal(room.Id, block.RoomId);
        await module.MigrateAsync(firstModule, ct);
        await legacy.MigrateAsync(previousOwnership, ct);
        Assert.Equal(identities, await Identities());
        Assert.Equal(room.Id, (await host.Schedules.AsNoTracking().SingleAsync(ct)).RoomId);
        Assert.Equal(originalBlock, (await host.ScheduleBlocks.AsNoTracking().SingleAsync(ct)).Id);

        Task<long[]> Identities() => host.Database.SqlQueryRaw<long>(
            """SELECT oid::bigint AS "Value" FROM pg_class WHERE relname IN ('activities','schedule','schedule_blocks') ORDER BY relname""").ToArrayAsync(ct);
    }
}
