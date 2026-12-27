using Fastasys.Tests.testHelpers;
using Fastasys.ApiService.Modules.Activities.Pool;
using Fastasys.ApiService.Modules.Activities.Karma;
using Fastasys.ApiService.Modules.Activities.Contracts;
using System.Security.Claims;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Tests;

// Pins the "Tilmeldinger" tables of the previous system activity page (visaktivitet.phtml, ActivityModel::getDoubleBookings
// and getDesiredActivityStats, Afviklinger::getSignupByType, Deltagere::isBusyBetween)
public class ActivitySignupsControllerTests
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    // Wednesday 24 March 2027 at the given UTC hour
    private static DateTime Wednesday(int hour) => new(2027, 3, 24, hour, 0, 0, DateTimeKind.Utc);

    private sealed class FakeAuthorization(bool mayEditParticipants) : IAuthorizationService
    {
        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object? resource, IEnumerable<IAuthorizationRequirement> requirements) =>
            Task.FromResult(mayEditParticipants ? AuthorizationResult.Success() : AuthorizationResult.Failed());

        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object? resource, string policyName) =>
            Task.FromResult(mayEditParticipants ? AuthorizationResult.Success() : AuthorizationResult.Failed());
    }

    private static ActivitySignupsController CreateController(FastasysDbContext db, bool mayEditParticipants = true) =>
        new(db, new FakeAuthorization(mayEditParticipants), new KarmaService(db)) { ControllerContext = TeamPlacementTestContext.Create() };

    private static FastasysDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<FastasysDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        var context = new FastasysDbContext(options);
        context.Database.EnsureCreated();
        return context;
    }

    private static T Ok<T>(ActionResult<T> result) =>
        Assert.IsAssignableFrom<T>(Assert.IsAssignableFrom<ObjectResult>(result.Result).Value);

    // Activity 1 ("Spillet", time-exclusive, can't be replayed) with schedules 10 (Wednesday 10-14) and 11 (18-22),
    // run 100 on schedule 10 and run 110 on schedule 11; activity 2 ("Andet") with schedule 20 at the given time
    private static async Task<FastasysDbContext> SeedAsync(Action<FastasysDbContext> setup, DateTime? otherStart = null, bool replayable = false, bool timeExclusive = true)
    {
        var db = CreateDbContext();
        db.Rooms.Add(new Room { Id = 1, Name = "Lokale" });
        db.Activities.AddRange(
            new Activity { Id = 1, Title = "Spillet", MaxPlayersPerTeam = 5, GameMastersPerTeam = 1, IsReplayable = replayable, IsTimeExclusive = timeExclusive },
            new Activity { Id = 2, Title = "Andet", MaxPlayersPerTeam = 5, GameMastersPerTeam = 1 });
        var other = otherStart ?? Wednesday(18);
        db.Schedules.AddRange(
            new Schedule { Id = 10, ActivityId = 1, StartTime = Wednesday(10), EndTime = Wednesday(14) },
            new Schedule { Id = 11, ActivityId = 1, StartTime = Wednesday(18), EndTime = Wednesday(22) },
            new Schedule { Id = 20, ActivityId = 2, StartTime = other, EndTime = other.AddHours(4) });
        db.Runs.AddRange(
            new Run { Id = 100, ScheduleId = 10, Number = 1, RoomId = 1 },
            new Run { Id = 110, ScheduleId = 11, Number = 1, RoomId = 1 },
            new Run { Id = 200, ScheduleId = 20, Number = 1, RoomId = 1 });
        for (var id = 1; id <= 4; id++)
        {
            db.Participants.Add(new Participant { Id = id, FirstName = $"Fornavn{id}", LastName = $"Efternavn{id}" });
        }

        await db.SaveChangesAsync(Ct);
        setup(db);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        return db;
    }

    private static ScheduleSignup Wish(int participantId, int scheduleId, RunSeatRole role, int priority) =>
        new() { ParticipantId = participantId, ScheduleId = scheduleId, Role = role, Priority = priority };

    private static RunSeat Seat(int runId, int seatNumber, int participantId, RunSeatRole role = RunSeatRole.Player) =>
        new() { RunId = runId, SeatNumber = seatNumber, ParticipantId = participantId, Role = role };

    private static async Task<IReadOnlyList<SignupPoolRowDto>> RowsAsync(FastasysDbContext db, int scheduleId, bool mayEditParticipants = true) =>
        Ok(await CreateController(db, mayEditParticipants).Get(1)).Single(s => s.ScheduleId == scheduleId).Signups;

    [Fact]
    public async Task Get_IsNotFoundForAnUnknownActivity()
    {
        using var db = CreateDbContext();

        Assert.IsType<NotFoundObjectResult>((await CreateController(db).Get(99)).Result);
    }

    [Fact]
    public async Task Get_ListsEachScheduleWithGameMastersFirstAndThenByPriority()
    {
        using var db = await SeedAsync(d => d.ScheduleSignups.AddRange(
            Wish(1, 10, RunSeatRole.Player, 2),
            Wish(2, 10, RunSeatRole.Player, 1),
            Wish(3, 10, RunSeatRole.GameMaster, 0),
            Wish(4, 20, RunSeatRole.Player, 1)));

        var tables = Ok(await CreateController(db).Get(1));

        Assert.Equal([10, 11], tables.Select(t => t.ScheduleId));
        Assert.Equal([3, 2, 1], tables[0].Signups.Select(r => r.ParticipantId));
        Assert.Empty(tables[1].Signups);
        var row = tables[0].Signups[0];
        Assert.Equal("Fornavn3 Efternavn3", row.Name);
        Assert.Equal((RunSeatRole.GameMaster, 0), (row.Role, row.Priority));
    }

    [Fact]
    public async Task Get_DoesNotExposeAnnulledParticipantsInTheSignupPool()
    {
        using var db = await SeedAsync(d =>
        {
            d.Participants.Single(p => p.Id == 1).IsAnnulled = true;
            d.ScheduleSignups.AddRange(
                Wish(1, 10, RunSeatRole.Player, 1),
                Wish(2, 10, RunSeatRole.Player, 2));
        });

        Assert.Equal(2, Assert.Single(await RowsAsync(db, 10)).ParticipantId);
    }

    [Fact]
    public async Task Get_ShowsEachParticipantsCurrentKarma_AsTheRunsDo()
    {
        // The previous system's table has a karma column; it is the participant's total over all wishes and seats
        using var db = await SeedAsync(d =>
        {
            d.Activities.Single(a => a.Id == 2).KarmaType = KarmaType.Big;
            d.ScheduleSignups.AddRange(
                Wish(1, 10, RunSeatRole.Player, 1),
                Wish(2, 10, RunSeatRole.Player, 2),
                Wish(3, 10, RunSeatRole.GameMaster, 0));
            d.RunSeats.Add(Seat(200, 1, 1));
        });

        var karma = (await RowsAsync(db, 10)).ToDictionary(r => r.ParticipantId, r => r.Karma);

        Assert.Equal(-2, karma[1]); // -12 for the single first priority, +10 for the seat on the big-karma activity
        Assert.Equal(-1, karma[2]);
        Assert.Equal(-7, karma[3]);
    }

    [Fact]
    public async Task Get_ShowsTheChosenName()
    {
        // The nickname when there is one, otherwise the legal name, trimmed like the previous system Deltagere::getName
        // (agreed 2026-11-21; the previous system's table shows fornavn and efternavn)
        using var db = await SeedAsync(d =>
        {
            d.Participants.Single(p => p.Id == 1).Nickname = "Kaldenavn";
            d.Participants.Single(p => p.Id == 2).FirstName = "";
            d.ScheduleSignups.AddRange(
                Wish(1, 10, RunSeatRole.Player, 1),
                Wish(2, 10, RunSeatRole.Player, 2),
                Wish(3, 10, RunSeatRole.Player, 3));
        });

        var names = (await RowsAsync(db, 10)).ToDictionary(r => r.ParticipantId, r => r.Name);

        Assert.Equal("Kaldenavn", names[1]);
        Assert.Equal("Efternavn2", names[2]);
        Assert.Equal("Fornavn3 Efternavn3", names[3]);
    }

    [Fact]
    public async Task Get_ShowsTheAgeTheLanguageFlagAndTheNote()
    {
        using var db = await SeedAsync(d =>
        {
            var p = d.Participants.Single(x => x.Id == 1);
            p.BirthDate = new DateOnly(2000, 1, 1);
            p.ActivityLanguages = [ParticipantLanguage.English];
            p.CommentNote = "  Glæder mig  ";
            var other = d.Participants.Single(x => x.Id == 2);
            other.ActivityLanguages = [ParticipantLanguage.Danish, ParticipantLanguage.English];
            d.ScheduleSignups.AddRange(Wish(1, 10, RunSeatRole.Player, 1), Wish(2, 10, RunSeatRole.Player, 2));
        });

        var rows = await RowsAsync(db, 10);
        var hidden = await RowsAsync(db, 10, mayEditParticipants: false);

        Assert.True(rows[0].Age >= 26);
        Assert.Equal("uk", rows[0].Language);
        Assert.Equal("Glæder mig", rows[0].Note);
        // The previous system shows a flag only for exactly Danish or exactly English
        Assert.Null(rows[1].Language);
        // An unknown birth date has no age (the previous system: the years since 1970)
        Assert.Null(rows[1].Age);
        // The notes are for users who may edit participants
        Assert.Null(hidden[0].Note);
    }

    [PostgresFact]
    public async Task PoolParticipantProjectionReadsLanguagesAndOnlyAuthorizedNotes()
    {
        await using var database = await PostgresTestDatabase.CreateAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        await db.Database.MigrateAsync(Ct);
        var activity = new Activity { Title = "Pool", MaxPlayersPerTeam = 5 };
        var schedule = new Schedule { Activity = activity, StartTime = Wednesday(10), EndTime = Wednesday(14) };
        var participant = new Participant
        {
            FirstName = "Test",
            Nickname = "Chosen",
            ActivityLanguages = [ParticipantLanguage.English],
            CommentNote = "  staff note  ",
            IsActivityLocked = true,
        };
        var annulled = new Participant { FirstName = "Annulled", IsAnnulled = true };
        db.AddRange(schedule, participant, annulled);
        await db.SaveChangesAsync(Ct);
        db.ScheduleSignups.AddRange(Wish(participant.Id, schedule.Id, RunSeatRole.Player, 1),
            Wish(annulled.Id, schedule.Id, RunSeatRole.Player, 2));
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        var visible = Assert.Single(Assert.Single(Ok(await CreateController(db).Get(activity.Id))).Signups);
        var hidden = Assert.Single(Assert.Single(Ok(await CreateController(db, false).Get(activity.Id))).Signups);
        Assert.Equal(participant.Id, visible.ParticipantId);
        Assert.Equal("Chosen", visible.Name);
        Assert.Equal("uk", visible.Language);
        Assert.Equal([ParticipantLanguage.English], visible.ActivityLanguages);
        Assert.True(visible.IsLocked);
        Assert.Equal("staff note", visible.Note);
        Assert.Null(hidden.Note);
    }

    [Fact]
    public async Task Get_HidesTheParticipantsWhoAreOnATeam()
    {
        // On the schedule's runs (any role): every row of theirs on the schedule. Playing on another run of the
        // activity: their player rows, as the activity can't be replayed.
        using var db = await SeedAsync(d =>
        {
            d.RunSeats.AddRange(Seat(100, 1, 1, RunSeatRole.GameMaster), Seat(110, 1, 2));
            d.ScheduleSignups.AddRange(
                Wish(1, 10, RunSeatRole.Player, 1),
                Wish(2, 10, RunSeatRole.Player, 1),
                Wish(2, 10, RunSeatRole.GameMaster, 0),
                Wish(3, 10, RunSeatRole.Player, 1));
        });

        var onTeam = (await RowsAsync(db, 10)).ToDictionary(r => (r.ParticipantId, r.Role), r => r.IsOnTeam);

        Assert.True(onTeam[(1, RunSeatRole.Player)]);
        Assert.True(onTeam[(2, RunSeatRole.Player)]);
        Assert.False(onTeam[(2, RunSeatRole.GameMaster)]);
        Assert.False(onTeam[(3, RunSeatRole.Player)]);
    }

    [Fact]
    public async Task Get_ShowsPlayersOfAReplayableActivityOnItsOtherSchedules()
    {
        using var db = await SeedAsync(
            d =>
            {
                d.RunSeats.Add(Seat(110, 1, 2));
                d.ScheduleSignups.Add(Wish(2, 10, RunSeatRole.Player, 1));
            },
            replayable: true);

        Assert.False((await RowsAsync(db, 10)).Single().IsOnTeam);
    }

    [Fact]
    public async Task Get_MarksParticipantsWhoAreBusyThen()
    {
        // Participant 1 plays the other activity at 12-16 (time-exclusive); participant 2 plays it at 14-18 (touching)
        using var db = await SeedAsync(
            d =>
            {
                d.RunSeats.Add(Seat(200, 1, 1));
                d.ScheduleSignups.AddRange(Wish(1, 10, RunSeatRole.Player, 1), Wish(2, 10, RunSeatRole.Player, 2));
            },
            otherStart: Wednesday(12));

        var rows = await RowsAsync(db, 10);

        Assert.True(rows.Single(r => r.ParticipantId == 1).IsBusy);
        Assert.False(rows.Single(r => r.ParticipantId == 2).IsBusy);
    }

    [Fact]
    public async Task Get_MarksNoOneBusyForAnActivityThatIsNotTimeExclusive()
    {
        using var db = await SeedAsync(
            d =>
            {
                d.RunSeats.Add(Seat(200, 1, 1));
                d.ScheduleSignups.Add(Wish(1, 10, RunSeatRole.Player, 1));
            },
            otherStart: Wednesday(12),
            timeExclusive: false);

        Assert.False((await RowsAsync(db, 10)).Single().IsBusy);
    }

    [Fact]
    public async Task Get_MarksActivityLockedParticipants()
    {
        using var db = await SeedAsync(d =>
        {
            d.Participants.Single(p => p.Id == 1).IsActivityLocked = true;
            d.ScheduleSignups.Add(Wish(1, 10, RunSeatRole.Player, 1));
        });

        Assert.True((await RowsAsync(db, 10)).Single().IsLocked);
    }

    [Fact]
    public async Task Get_MarksAGameMasterWithAnotherWishAtTheSameTimeAsDoubleBooked()
    {
        // Participant 1 wants to run schedule 10 (10-14) and play the other activity at 12-16: every row of theirs on
        // schedule 10 is marked. Participant 2 only wants to play both, participant 3 runs it and plays at 14-18.
        using var db = await SeedAsync(
            d => d.ScheduleSignups.AddRange(
                Wish(1, 10, RunSeatRole.GameMaster, 0),
                Wish(1, 10, RunSeatRole.Player, 1),
                Wish(1, 20, RunSeatRole.Player, 1),
                Wish(2, 10, RunSeatRole.Player, 1),
                Wish(2, 20, RunSeatRole.Player, 1)),
            otherStart: Wednesday(12));

        var rows = await RowsAsync(db, 10);

        Assert.All(rows.Where(r => r.ParticipantId == 1), r => Assert.True(r.IsDoubleBooked));
        Assert.False(rows.Single(r => r.ParticipantId == 2).IsDoubleBooked);
    }

    [Fact]
    public async Task Get_ShowsTheHeartFromTheWantedNumberOfActivities()
    {
        // Participant 1 wants 2 and plays 2: a filled heart. Participant 2 wants 3 and plays 1: an empty one.
        // Participant 3 wants none: no heart. Participant 4 wants 2 and plays 2 with two wishes on the activity: a filled
        // heart (fixed 2026-11-14: the previous system counted each seat once per wish, so it showed an empty one).
        using var db = await SeedAsync(d =>
        {
            d.Participants.Single(p => p.Id == 1).DesiredActivities = 2;
            d.Participants.Single(p => p.Id == 2).DesiredActivities = 3;
            d.Participants.Single(p => p.Id == 4).DesiredActivities = 2;
            d.RunSeats.AddRange(Seat(200, 1, 1), Seat(110, 1, 1), Seat(200, 2, 2), Seat(200, 3, 4), Seat(110, 2, 4));
            d.ScheduleSignups.AddRange(
                Wish(1, 10, RunSeatRole.Player, 1),
                Wish(2, 10, RunSeatRole.Player, 1),
                Wish(3, 10, RunSeatRole.Player, 1),
                Wish(4, 10, RunSeatRole.Player, 1),
                Wish(4, 11, RunSeatRole.Player, 2));
        }, replayable: true);

        var hearts = (await RowsAsync(db, 10)).ToDictionary(r => r.ParticipantId, r => r.DesiredActivitiesReached);

        Assert.True(hearts[1]);
        Assert.False(hearts[2]);
        Assert.Null(hearts[3]);
        Assert.True(hearts[4]);
    }
}
