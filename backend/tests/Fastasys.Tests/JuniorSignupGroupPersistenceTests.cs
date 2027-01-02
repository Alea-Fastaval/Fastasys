using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.Modules.Activities.Wishes;
using Fastasys.Modules.Activities.JuniorSignup;
using Fastasys.ApiService.Modules.Activities.Catalog;
using Fastasys.Modules.Activities.Runs;
using Fastasys.ApiService.Modules.Signup.Evaluation;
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
    public async Task AutomaticGroupUsesArbitraryRealOccurrencesAndDerivedTeamCapacityWithoutLosingItsIdentity()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(ct);
        await using var host = new FastasysDbContext(database.Options);
        await using var owner = new ActivitiesDbContext(database.ActivitiesOptions);
        var activity = new Activity { Title = "Automatic Junior", Type = ActivityType.Junior, MaxPlayersPerTeam = 6 };
        var person = new Participant { FirstName = "Test" };
        var room = new Room { Name = "Synthetic room" };
        var start = new DateTime(2027, 3, 27, 8, 0, 0, DateTimeKind.Utc);
        var day = new DateOnly(2027, 3, 27);
        var settings = new JuniorSignupDaySettings(day.AddDays(-3), day.AddDays(1), 4);
        var morning = new Schedule { Activity = activity, StartTime = start, EndTime = start.AddHours(2) };
        host.AddRange(morning, room, person);
        await host.SaveChangesAsync(ct);
        var operations = new JuniorSignupGroupOperations(owner);
        Assert.Equal(JuniorSignupGroupStatus.Saved, (await operations.SetAutomaticAsync(activity.Id, true, settings, ct)).Status);
        var first = Assert.Single((await operations.ReadAsync(activity.Id, settings, ct))!);
        Assert.NotNull(first.GroupId);
        Assert.True(first.CapacityDerived);
        Assert.Equal(0, first.MaxPlayerWishes); // no actual team yet
        Assert.Equal(new[] { morning.Id }, first.ScheduleIds);
        var schedules = new ActivityScheduleOperations(owner);
        var eveningStart = start.AddHours(7);
        ScheduleDraft Draft(DateTime from, DateTime to, bool signup = true) =>
            new(from, to, null, null, null, signup, true, settings.Cutoff, settings);
        var eveningId = await schedules.CreateAsync(activity.Id, Draft(eveningStart, eveningStart.AddHours(2)), ct);
        var morningTeam = new Run { ScheduleId = morning.Id, RoomId = room.Id, Number = 1 };
        var eveningTeam = new Run { ScheduleId = eveningId, RoomId = room.Id, Number = 1 };
        host.AddRange(morningTeam, eveningTeam);
        await host.SaveChangesAsync(ct);
        var both = Assert.Single((await operations.ReadAsync(activity.Id, settings, ct))!);
        Assert.Equal(first.GroupId, both.GroupId);
        Assert.Equal(12, both.MaxPlayerWishes);
        Assert.Equal(new[] { morning.Id, eveningId }.Order(), both.ScheduleIds);
        var facts = ParticipantModuleTestServices.Resolve<IActivitySignupFacts>(host);
        var group = Assert.Single(await facts.ReadJuniorSignupGroupsAsync(null, ct));
        var members = SignupEngineLoader.EligibleGroupMembers(group, await facts.ReadRunsAsync(null, ct), settings.Cutoff).ToArray();
        Assert.Equal(12, SignupEngineLoader.GroupPlayerCapacity(group, members));
        Assert.Equal(start, members.Min(member => member.StartTime));
        Assert.Equal(eveningStart.AddHours(2), members.Max(member => member.EndTime));
        owner.JuniorSignupGroupWishes.Add(new OwnerWish { GroupId = first.GroupId!.Value, ParticipantId = person.Id, Role = RunSeatRole.Player, Priority = 1 });
        await owner.SaveChangesAsync(ct);
        // Explicit signup opt-out removes capacity but preserves the group and saved wish.
        await schedules.UpdateAsync(eveningId, Draft(eveningStart, eveningStart.AddHours(2), false), null, null, ct);
        var reduced = Assert.Single((await operations.ReadAsync(activity.Id, settings, ct))!);
        Assert.Equal(first.GroupId, reduced.GroupId);
        Assert.Equal(6, reduced.MaxPlayerWishes);
        Assert.Equal(1, reduced.PlayerWishes);
        group = Assert.Single(await facts.ReadJuniorSignupGroupsAsync(null, ct));
        members = SignupEngineLoader.EligibleGroupMembers(group, await facts.ReadRunsAsync(null, ct), settings.Cutoff).ToArray();
        Assert.Equal(morning.Id, Assert.Single(members).Id);
        Assert.Equal(6, SignupEngineLoader.GroupPlayerCapacity(group, members));
        // A real team removal and a player-per-team change change the offer, not the saved preference.
        await new ActivityRunWrites(owner).DeleteRunAsync(morningTeam.Id, false, ct);
        Assert.Equal(0, Assert.Single((await operations.ReadAsync(activity.Id, settings, ct))!).MaxPlayerWishes);
        Assert.Empty(SignupEngineLoader.EligibleGroupMembers(group, await facts.ReadRunsAsync(null, ct), settings.Cutoff));
        await schedules.UpdateAsync(eveningId, Draft(eveningStart, eveningStart.AddHours(2)), null, null, ct);
        var ownerActivity = await owner.Activities.SingleAsync(row => row.Id == activity.Id, ct);
        ownerActivity.MaxPlayersPerTeam = 4;
        await owner.SaveChangesAsync(ct);
        Assert.Equal(4, Assert.Single((await operations.ReadAsync(activity.Id, settings, ct))!).MaxPlayerWishes);
        await schedules.UpdateAsync(eveningId, Draft(eveningStart, eveningStart.AddHours(2), false), null, null, ct);
        Assert.Equal(0, Assert.Single((await operations.ReadAsync(activity.Id, settings, ct))!).MaxPlayerWishes);
        Assert.Equal(JuniorSignupGroupStatus.Conflict, (await operations.SetAutomaticAsync(activity.Id, false, settings, ct)).Status);
        Assert.Single(await host.JuniorSignupGroupWishes.AsNoTracking().Where(wish => wish.GroupId == first.GroupId).ToListAsync(ct));
        Assert.Empty(await host.ScheduleSignups.AsNoTracking().ToListAsync(ct));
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
