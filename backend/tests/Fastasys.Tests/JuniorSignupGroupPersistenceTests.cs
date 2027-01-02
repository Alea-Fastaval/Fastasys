using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.Modules.Activities.Wishes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using ActivitiesDbContext = Fastasys.Modules.Activities.Persistence.ActivitiesDbContext;
using OwnerGroup = Fastasys.Modules.Activities.Persistence.JuniorSignupGroup;
using OwnerMember = Fastasys.Modules.Activities.Persistence.JuniorSignupGroupMember;
using OwnerWish = Fastasys.Modules.Activities.Persistence.JuniorSignupGroupWish;

namespace Fastasys.Tests;

public sealed class JuniorSignupGroupPersistenceTests
{
    [PostgresFact]
    public async Task GroupIdentityHasIndependentCapAndRetainedWishWithoutWritingPhysicalPreferences()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(ct);
        await using var host = new FastasysDbContext(database.Options);
        await using var owner = new ActivitiesDbContext(database.ActivitiesOptions);
        var activity = new Activity { Title = "Test Junior RPG", Type = ActivityType.Junior, MaxSignups = 1 };
        var retainedActivity = new Activity { Title = "Retained group", Type = ActivityType.Junior };
        var person = new Participant { FirstName = "Test" };
        var other = new Participant { FirstName = "Other" };
        var annulled = new Participant { FirstName = "Annulled", IsAnnulled = true };
        var day = new DateOnly(2027, 3, 27);
        var start = new DateTime(2027, 3, 27, 8, 0, 0, DateTimeKind.Utc);
        Schedule ScheduleAt(Activity game, int hour) => new() { Activity = game, StartTime = start.AddHours(hour), EndTime = start.AddHours(hour + 2) };
        var morning = ScheduleAt(activity, 0);
        var afternoon = ScheduleAt(activity, 4);
        var retained = ScheduleAt(retainedActivity, 0);
        host.AddRange(morning, afternoon, retained, person, other, annulled);
        await host.SaveChangesAsync(ct);
        var group = new OwnerGroup
        {
            ActivityId = activity.Id,
            ConventionDay = day,
            MaxPlayerWishes = 3,
            Members = [new OwnerMember { ScheduleId = morning.Id }, new OwnerMember { ScheduleId = afternoon.Id }]
        };
        var retainedGroup = new OwnerGroup
        {
            ActivityId = retainedActivity.Id,
            ConventionDay = day,
            Members = [new OwnerMember { ScheduleId = retained.Id }]
        };
        owner.AddRange(group, retainedGroup);
        owner.JuniorSignupGroupWishes.AddRange(
            new OwnerWish { Group = group, ParticipantId = person.Id, Role = RunSeatRole.Player, Priority = 1 },
            new OwnerWish { Group = group, ParticipantId = other.Id, Role = RunSeatRole.Player, Priority = 1 },
            new OwnerWish { Group = group, ParticipantId = annulled.Id, Role = RunSeatRole.Player, Priority = 1 },
            new OwnerWish { Group = retainedGroup, ParticipantId = person.Id, Role = RunSeatRole.Player, Priority = 2 });
        await owner.SaveChangesAsync(ct);

        var facts = ParticipantModuleTestServices.Resolve<IActivitySignupFacts>(host);
        var groups = await facts.ReadJuniorSignupGroupsAsync(person.Id, ct);
        var option = Assert.Single(groups, g => g.Id == group.Id);
        Assert.Equal(3, option.MaxPlayerWishes);
        Assert.Equal(1, option.PlayerWishes);
        Assert.Equal(new[] { morning.Id, afternoon.Id }.Order(), option.MemberScheduleIds);
        var runs = await facts.ReadRunsAsync(person.Id, ct);
        Assert.All(runs.Where(row => row.ActivityId == activity.Id), row =>
        {
            Assert.Equal(group.Id, row.JuniorSignupGroupId);
            Assert.Equal(0, row.Players);
        });
        var writes = new ActivityWishWrites(owner);
        ReviewedJuniorGroupWish[] reviewed = [new(group.Id, RunSeatRole.Player), new(retainedGroup.Id, RunSeatRole.Player)];
        async Task Edit(bool commit)
        {
            await using var transaction = await host.Database.BeginTransactionAsync(ct);
            Assert.True(await facts.LockSignupChoicesAsync([], [group.Id, retainedGroup.Id], ct));
            await writes.ReplaceReviewedGroupsAsync(person.Id, reviewed, new HashSet<int> { group.Id },
                [new JuniorGroupWish(group.Id, RunSeatRole.Player, 3)], transaction.GetDbTransaction(), ct);
            if (commit) await transaction.CommitAsync(ct); else await transaction.RollbackAsync(ct);
        }
        await Edit(false);
        Assert.Equal(1, await Priority());
        await Edit(true);
        Assert.Equal(3, await Priority());
        Assert.Equal(2, await host.JuniorSignupGroupWishes.CountAsync(row => row.ParticipantId == person.Id, ct));
        Assert.Empty(await host.ScheduleSignups.ToListAsync(ct));
        Assert.False(option.OwnAssigned);

        // Staff allocation and the wish remain separate. A later self-service review may change priority,
        // but cannot remove the wish/role underneath an actual active allocation.
        var room = new Room { Name = "Synthetic AM" };
        var team = new Run { ScheduleId = morning.Id, Room = room, Number = 1 };
        host.Add(new RunSeat { Run = team, ParticipantId = person.Id, SeatNumber = 1, Role = RunSeatRole.Player });
        await host.SaveChangesAsync(ct);
        Assert.True(Assert.Single(await facts.ReadJuniorSignupGroupsAsync(person.Id, ct), item => item.Id == group.Id).OwnAssigned);
        await using (var transaction = await host.Database.BeginTransactionAsync(ct))
        {
            Assert.True(await facts.LockSignupChoicesAsync([], [group.Id], ct));
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => writes.ReplaceReviewedGroupsAsync(person.Id, reviewed,
                new HashSet<int> { group.Id }, [], transaction.GetDbTransaction(), ct));
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => writes.ReplaceReviewedGroupsAsync(person.Id, reviewed,
                new HashSet<int> { group.Id }, [new JuniorGroupWish(group.Id, RunSeatRole.Player, 3), new JuniorGroupWish(group.Id, RunSeatRole.GameMaster, 0)], transaction.GetDbTransaction(), ct));
            await transaction.RollbackAsync(ct);
        }
        Assert.Equal(3, await Priority());
        Assert.Single(await host.RunSeats.AsNoTracking().Where(seat => seat.ParticipantId == person.Id).ToListAsync(ct));

        Task<int> Priority() => host.JuniorSignupGroupWishes.AsNoTracking().Where(row => row.ParticipantId == person.Id && row.GroupId == group.Id)
            .Select(row => row.Priority).SingleAsync(ct);
    }

    [PostgresFact]
    public async Task GroupLockSerializesConcurrentWishCapacityReviewAndChecksMissingIdentity()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(ct);
        await using var host = new FastasysDbContext(database.Options);
        await using var owner = new ActivitiesDbContext(database.ActivitiesOptions);
        var activity = new Activity { Title = "Group", Type = ActivityType.Junior };
        var person = new Participant { FirstName = "Test" };
        var start = new DateTime(2027, 3, 27, 8, 0, 0, DateTimeKind.Utc);
        var morning = new Schedule { Activity = activity, StartTime = start, EndTime = start.AddHours(2) };
        var afternoon = new Schedule { Activity = activity, StartTime = start.AddHours(4), EndTime = start.AddHours(6) };
        host.AddRange(morning, afternoon, person);
        await host.SaveChangesAsync(ct);
        var group = new OwnerGroup
        {
            ActivityId = activity.Id,
            ConventionDay = new DateOnly(2027, 3, 27),
            MaxPlayerWishes = 1,
            Members = [new OwnerMember { ScheduleId = morning.Id }, new OwnerMember { ScheduleId = afternoon.Id }]
        };
        owner.JuniorSignupGroups.Add(group);
        await owner.SaveChangesAsync(ct);

        await using var first = await host.Database.BeginTransactionAsync(ct);
        var facts = ParticipantModuleTestServices.Resolve<IActivitySignupFacts>(host);
        Assert.True(await facts.LockSignupChoicesAsync([], [group.Id], ct));
        await new ActivityWishWrites(owner).ReplaceReviewedGroupsAsync(person.Id, [], new HashSet<int> { group.Id },
            [new JuniorGroupWish(group.Id, RunSeatRole.Player, 1)], first.GetDbTransaction(), ct);

        await using var secondHost = new FastasysDbContext(database.Options);
        await using var second = await secondHost.Database.BeginTransactionAsync(ct);
        var waitingFacts = ParticipantModuleTestServices.Resolve<IActivitySignupFacts>(secondHost);
        var waiting = waitingFacts.LockSignupChoicesAsync([], [group.Id], ct);
        Assert.NotSame(waiting, await Task.WhenAny(waiting, Task.Delay(150, ct)));
        await first.CommitAsync(ct);
        Assert.True(await waiting.WaitAsync(TimeSpan.FromSeconds(10), ct));
        Assert.Equal(1, Assert.Single(await waitingFacts.ReadJuniorSignupGroupsAsync(null, ct)).PlayerWishes);
        Assert.False(await waitingFacts.LockSignupChoicesAsync([], [int.MaxValue], ct));
        await second.RollbackAsync(ct);
    }
}
