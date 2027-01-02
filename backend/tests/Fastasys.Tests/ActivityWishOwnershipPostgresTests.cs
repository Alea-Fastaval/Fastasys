using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.Modules.Activities.Wishes;
using ActivitiesDbContext = Fastasys.Modules.Activities.Persistence.ActivitiesDbContext;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;

namespace Fastasys.Tests;

public sealed class ActivityWishOwnershipPostgresTests
{
    [PostgresFact]
    public async Task AdoptionAndSharedReviewPreserveUnreviewedAndUnofferedWishes()
    {
        const string previousOwnership = "20261228183510_TransferActivityCatalogSchedulesOwnership";
        const string previousModule = "20261228183513_AdoptExistingActivityCatalogSchedules";
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var host = new FastasysDbContext(database.Options);
        var legacy = host.GetService<IMigrator>();
        await legacy.MigrateAsync(previousOwnership, ct);

        var activityId = await PostgresTestDatabase.InsertLegacyActivityAsync(host, "Legacy activity", ct);
        var person = new Participant { FirstName = "Test" };
        var start = new DateTime(2027, 3, 25, 8, 0, 0, DateTimeKind.Utc);
        Schedule ScheduleAt(int hour) => new() { ActivityId = activityId, StartTime = start.AddHours(hour), EndTime = start.AddHours(hour + 1) };
        var offered = ScheduleAt(0);
        var unoffered = ScheduleAt(1);
        var unreviewed = ScheduleAt(2);
        var newWish = ScheduleAt(3);
        host.AddRange(offered, unoffered, unreviewed, newWish, person);
        foreach (var schedule in new[] { offered, unoffered, unreviewed })
            host.Add(new ScheduleSignup { Participant = person, Schedule = schedule, Role = RunSeatRole.Player, Priority = 1 });
        await host.SaveChangesAsync(ct);
        var identity = await Identity();

        await using var owner = new ActivitiesDbContext(database.ActivitiesOptions);
        var module = owner.GetService<IMigrator>();
        await module.MigrateAsync(previousModule, ct);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => owner.Database.MigrateAsync(ct));
        await legacy.MigrateAsync(cancellationToken: ct);
        await owner.Database.MigrateAsync(ct);
        Assert.False(owner.Database.HasPendingModelChanges());
        Assert.False(host.Database.HasPendingModelChanges());
        Assert.Equal(identity, await Identity());

        var writes = new ActivityWishWrites(owner);
        ReviewedActivityWish[] reviewed = [new(offered.Id, RunSeatRole.Player), new(unoffered.Id, RunSeatRole.Player)];
        async Task Edit(bool commit)
        {
            await using var transaction = await host.Database.BeginTransactionAsync(ct);
            await writes.ReplaceReviewedAsync(person.Id, reviewed, new HashSet<int> { offered.Id, newWish.Id },
                [new ActivitySignupWish(newWish.Id, RunSeatRole.Player, 3)], transaction.GetDbTransaction(), ct);
            Assert.Equal(new[] { unoffered.Id, unreviewed.Id, newWish.Id }.Order(), await Ids());
            if (commit) await transaction.CommitAsync(ct); else await transaction.RollbackAsync(ct);
        }

        await Edit(false);
        Assert.Equal(new[] { offered.Id, unoffered.Id, unreviewed.Id }.Order(), await Ids());
        await Edit(true);
        Assert.Equal(new[] { unoffered.Id, unreviewed.Id, newWish.Id }.Order(), await Ids());
        await using (var transaction = await host.Database.BeginTransactionAsync(ct))
        {
            await writes.RemoveParticipantAsync(person.Id, transaction.GetDbTransaction(), ct);
            Assert.Empty(await Ids());
            await transaction.RollbackAsync(ct);
        }
        Assert.Equal(3, (await Ids()).Length);
        await module.MigrateAsync(previousModule, ct);
        await legacy.MigrateAsync(previousOwnership, ct);
        Assert.Equal(identity, await Identity());
        Assert.Equal(3, (await Ids()).Length);

        Task<int[]> Ids() => host.ScheduleSignups.AsNoTracking().Where(row => row.ParticipantId == person.Id).OrderBy(row => row.ScheduleId).Select(row => row.ScheduleId).ToArrayAsync(ct);
        Task<long> Identity() => host.Database.SqlQueryRaw<long>("""SELECT oid::bigint AS "Value" FROM pg_class WHERE relname = 'schedule_signups'""").SingleAsync(ct);
    }
}
