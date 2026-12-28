using Fastasys.ApiService.Workflows.Programme;
using Fastasys.ApiService.Modules.Activities.Seats;
using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Fastasys.Tests;

// Pins the previous system deltager/updateaktivitet (ParticipantController::updateAktiviteter, ParticipantModel::updateAktiviteter,
// editaktiviteter.phtml, imwedit.js setupAktivitet and ActivityController's getafviklinger/gethold/getholdneeds).
public class ParticipantSeatsControllerTests
{
    // Wednesday 24 March 2027 at the given UTC hour
    private static DateTime Wednesday(int hour) => new(2027, 3, 24, hour, 0, 0, DateTimeKind.Utc);

    private static ParticipantSeatsController CreateController(FastasysDbContext db) =>
        new(db, NullLogger<ParticipantSeatsController>.Instance, ParticipantModuleTestServices.Resolve<ProgrammeConflicts>(db), new ActivityRunTestServices(db));

    private static T Ok<T>(ActionResult<T> result) =>
        Assert.IsAssignableFrom<T>(Assert.IsAssignableFrom<ObjectResult>(result.Result).Value);

    // An activity with one schedule and one run (room 1), for 2-3 players and 1 game master
    private static (Activity Activity, Schedule Schedule, Run Run) AddGame(
        FastasysDbContext db, int id, string title, DateTime start, bool timeExclusive = true, bool canSignUp = true)
    {
        var activity = new Activity
        {
            Id = id,
            Title = title,
            TitleEnglish = $"{title} (en)",
            MinPlayersPerTeam = 2,
            MaxPlayersPerTeam = 3,
            GameMastersPerTeam = 1,
            IsTimeExclusive = timeExclusive,
            CanSignUp = canSignUp,
        };
        var schedule = new Schedule { Id = id * 10, ActivityId = id, StartTime = start, EndTime = start.AddHours(4) };
        var run = new Run { Id = id * 100, ScheduleId = schedule.Id, Number = 1, RoomId = 1 };
        db.AddRange(activity, schedule, run);
        return (activity, schedule, run);
    }

    private static async Task<FastasysDbContext> SeedAsync(PostgresTestDatabase database, Action<FastasysDbContext> setup, Action<Participant>? participant = null)
    {
        var db = new FastasysDbContext(database.Options);
        db.Rooms.Add(new Room { Id = 1, Name = "Lokale A1", Location = "Skolen" });
        var p = new Participant { Id = 1, FirstName = "Testa", LastName = "Testesen" };
        participant?.Invoke(p);
        db.Participants.Add(p);
        db.Participants.AddRange(
            new Participant { Id = 2, FirstName = "Anden", LastName = "Deltager" },
            new Participant { Id = 3, FirstName = "Tredje", LastName = "Deltager" },
            new Participant { Id = 4, FirstName = "Fjerde", LastName = "Deltager" });
        setup(db);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();
        return db;
    }

    private static RunSeat Seat(int runId, int seatNumber, int participantId, RunSeatRole role = RunSeatRole.Player) =>
        new() { RunId = runId, SeatNumber = seatNumber, ParticipantId = participantId, Role = role };

    private static void AssertResult(ActionResult<UpdateParticipantSeatsResultDto> result, bool isChanged, params int[] fullRunIds)
    {
        var dto = Ok(result);
        Assert.Equal(isChanged, dto.IsChanged);
        Assert.Equal(fullRunIds, dto.FullRunIds);
    }

    [PostgresFact]
    public async Task Get_IsNotFoundForAnUnknownParticipant()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = await SeedAsync(database, _ => { });

        Assert.IsType<NotFoundObjectResult>((await CreateController(db).Get(99)).Result);
    }

    [PostgresFact]
    public async Task Get_RefusesAnActivityLockedParticipant()
    {
        // The previous system: "Deltagerens aktiviteter kan ikke ændres." and back to the participant page
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = await SeedAsync(database, _ => { }, p => p.IsActivityLocked = true);

        Assert.IsType<ConflictObjectResult>((await CreateController(db).Get(1)).Result);
    }

    [PostgresFact]
    public async Task Get_ListsTheSeatsAndTheActivitiesThatCanBeSignedUpFor()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = await SeedAsync(database, d =>
        {
            AddGame(d, 1, "Zombier", Wednesday(8));
            AddGame(d, 2, "abekatte", Wednesday(18));
            AddGame(d, 3, "Æblekrig", Wednesday(18));
            AddGame(d, 4, "Lukket", Wednesday(18), canSignUp: false);
            d.RunSeats.Add(Seat(100, 1, 1, RunSeatRole.GameMaster));
        });

        var page = Ok(await CreateController(db).Get(1));

        Assert.Equal(1, page.ParticipantId);
        Assert.Equal(
            new[] { new ParticipantSeatDto(100, 1, RunSeatRole.GameMaster, "Zombier", "Zombier (en)", Wednesday(8), Wednesday(12)) },
            page.Seats);
        // kan_tilmeldes = nej is left out. strcmp order: upper case, then lower case, then æøå
        Assert.Equal(["Zombier", "abekatte", "Æblekrig"], page.Activities.Select(a => a.Title));
        var zombier = page.Activities[0];
        Assert.Equal("Zombier (en)", zombier.TitleEnglish);
        var schedule = Assert.Single(zombier.Schedules);
        Assert.Equal(10, schedule.Id);
        // The participant is the run's only game master, so it needs no more; it can use 3 players
        Assert.Equal(new SeatRunOptionDto(100, 1, true, false), Assert.Single(schedule.Runs));
    }

    [PostgresFact]
    public async Task Get_MarksTheRunsThatCanUseNoMorePlayers()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = await SeedAsync(database, d =>
        {
            AddGame(d, 1, "Fyldt", Wednesday(8));
            d.RunSeats.AddRange(Seat(100, 1, 2), Seat(100, 2, 3), Seat(100, 3, 4));
        });

        var run = Ok(await CreateController(db).Get(1)).Activities.Single().Schedules.Single().Runs.Single();

        Assert.False(run.CanUsePlayers);
        Assert.True(run.NeedsGameMasters);
    }

    [PostgresFact]
    public async Task Get_MarksTimeExclusiveSchedulesThatClashWithTheParticipantsSeats()
    {
        // The previous system ajaxGetAfviklinger: a schedule is disabled when its activity is time-exclusive and the participant
        // is busy then. Busy means a seat on a time-exclusive activity.
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = await SeedAsync(database, d =>
        {
            AddGame(d, 1, "Optaget", Wednesday(10));
            AddGame(d, 2, "Samtidig", Wednesday(12));
            AddGame(d, 3, "Samtidig, ikke eksklusiv", Wednesday(12), timeExclusive: false);
            AddGame(d, 4, "Lige efter", Wednesday(14));
            AddGame(d, 5, "Hyggeligt", Wednesday(18), timeExclusive: false);
            AddGame(d, 6, "Under hyggen", Wednesday(19));
            d.RunSeats.AddRange(Seat(100, 1, 1), Seat(500, 1, 1));
        });

        var busy = Ok(await CreateController(db).Get(1)).Activities
            .ToDictionary(a => a.Title, a => a.Schedules.Single().IsBusy);

        Assert.True(busy["Optaget"]);
        Assert.True(busy["Samtidig"]);
        Assert.False(busy["Samtidig, ikke eksklusiv"]);
        // 14:00 is when the seat at 10:00-14:00 ends; periods that only touch don't clash
        Assert.False(busy["Lige efter"]);
        // A seat on an activity that isn't time-exclusive doesn't make the participant busy
        Assert.False(busy["Under hyggen"]);
    }

    [PostgresFact]
    public async Task Get_CountsADesignersOwnGameAsBusyButDoesNotListIt()
    {
        // The previous system isBusyBetween goes through getPladser, so a designer's rows count; they are not seats, so they can't
        // be edited
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = await SeedAsync(database,
            d =>
            {
                AddGame(d, 1, "Mit spil", Wednesday(10));
                AddGame(d, 2, "Samtidig", Wednesday(12));
            },
            p => { p.OrganizerAreaId = OrganizerAreaIds.BoardGameDesignerId; p.GameActivityId = 1; });

        var page = Ok(await CreateController(db).Get(1));

        Assert.Empty(page.Seats);
        Assert.True(page.Activities.Single(a => a.Title == "Samtidig").Schedules.Single().IsBusy);
    }

    [PostgresFact]
    public async Task Get_ListsTheWishesWithTheRunTheirAddButtonGivesASeatOn()
    {
        // The previous system editaktiviteter.phtml shows "Tilføj" for a wish when a run of the schedule has room for the role
        // (Afviklinger::getGroupNeeding) and the participant isn't busy then (for time-exclusive activities). The previous system's
        // button never worked; fixed on 2026-11-13.
        static ScheduleSignup Wish(int scheduleId, RunSeatRole role, int priority) =>
            new() { ParticipantId = 1, ScheduleId = scheduleId, Role = role, Priority = priority };

        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);

        await using var db = await SeedAsync(database, d =>
        {
            AddGame(d, 1, "Andet hold har plads", Wednesday(8));
            d.Runs.Add(new Run { Id = 101, ScheduleId = 10, Number = 2, RoomId = 1 });
            d.RunSeats.AddRange(Seat(100, 1, 2), Seat(100, 2, 3), Seat(100, 3, 4));
            AddGame(d, 2, "Har spilleder", Wednesday(18));
            d.RunSeats.Add(Seat(200, 1, 2, RunSeatRole.GameMaster));
            AddGame(d, 3, "Optaget", Wednesday(13));
            AddGame(d, 4, "Siddeplads", Wednesday(14));
            d.RunSeats.Add(Seat(400, 1, 1));
            AddGame(d, 5, "Ikke eksklusiv", Wednesday(14), timeExclusive: false);
            d.ScheduleSignups.AddRange(
                Wish(10, RunSeatRole.Player, 1),
                Wish(20, RunSeatRole.GameMaster, 0),
                Wish(30, RunSeatRole.Player, 2),
                Wish(50, RunSeatRole.Player, 3));
        });

        var wishes = Ok(await CreateController(db).Get(1)).Wishes;

        Assert.Equal(
            new[]
            {
                new SeatWishDto(10, RunSeatRole.Player, 1, "Andet hold har plads", "Andet hold har plads (en)", Wednesday(8), Wednesday(12), 101, 2),
                // Busy with the seat at 14:00 on a time-exclusive activity
                new SeatWishDto(30, RunSeatRole.Player, 2, "Optaget", "Optaget (en)", Wednesday(13), Wednesday(17), null, null),
                new SeatWishDto(50, RunSeatRole.Player, 3, "Ikke eksklusiv", "Ikke eksklusiv (en)", Wednesday(14), Wednesday(18), 500, 1),
                // The run has its one game master
                new SeatWishDto(20, RunSeatRole.GameMaster, 0, "Har spilleder", "Har spilleder (en)", Wednesday(18), Wednesday(22), null, null),
            },
            wishes);
    }

    [PostgresFact]
    public async Task Update_ReplacesTheSeatsWithTheList()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = await SeedAsync(database, d =>
        {
            AddGame(d, 1, "Beholdes", Wednesday(8));
            AddGame(d, 2, "Fjernes", Wednesday(12));
            AddGame(d, 3, "Tilføjes", Wednesday(18));
            d.RunSeats.AddRange(Seat(100, 1, 1), Seat(200, 1, 1), Seat(300, 1, 2), Seat(300, 3, 3));
        });

        var result = await CreateController(db).Update(1, new UpdateParticipantSeatsDto(
        [
            new ParticipantSeatChoiceDto(100, RunSeatRole.Player),
            new ParticipantSeatChoiceDto(300, RunSeatRole.Player),
        ]));

        AssertResult(result, true);
        var seats = await db.RunSeats.AsNoTracking().Where(s => s.ParticipantId == 1).OrderBy(s => s.RunId).ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal([100, 300], seats.Select(s => s.RunId));
        // The first free seat number on run 300, where 1 and 3 are taken
        Assert.Equal(2, seats[1].SeatNumber);
        Assert.Equal(RunSeatRole.Player, seats[1].Role);
    }

    [PostgresFact]
    public async Task Update_ChangesTheRoleOfAKeptSeat()
    {
        // Fixed 2026-11-21: the previous system's updateAktiviteter matched on hold_id only, so a kept seat kept its old role
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = await SeedAsync(database, d =>
        {
            AddGame(d, 1, "Spil", Wednesday(8));
            d.RunSeats.AddRange(Seat(100, 1, 2), Seat(100, 2, 1, RunSeatRole.Player));
        });

        var result = await CreateController(db).Update(1, new UpdateParticipantSeatsDto([new ParticipantSeatChoiceDto(100, RunSeatRole.GameMaster)]));

        AssertResult(result, true);
        var seat = await db.RunSeats.AsNoTracking().SingleAsync(s => s.ParticipantId == 1, TestContext.Current.CancellationToken);
        Assert.Equal((RunSeatRole.GameMaster, 2), (seat.Role, seat.SeatNumber));
    }

    [PostgresFact]
    public async Task Update_KeepsTheRoleOfAKeptSeatWhenTheRunHasNoRoomForTheNewRole()
    {
        // The run has its one game master, so the player can't become one
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = await SeedAsync(database, d =>
        {
            AddGame(d, 1, "Spil", Wednesday(8));
            d.RunSeats.AddRange(Seat(100, 1, 2, RunSeatRole.GameMaster), Seat(100, 2, 1, RunSeatRole.Player));
        });

        var result = await CreateController(db).Update(1, new UpdateParticipantSeatsDto([new ParticipantSeatChoiceDto(100, RunSeatRole.GameMaster)]));

        AssertResult(result, false, 100);
        var seat = await db.RunSeats.AsNoTracking().SingleAsync(s => s.ParticipantId == 1, TestContext.Current.CancellationToken);
        Assert.Equal(RunSeatRole.Player, seat.Role);
    }

    [PostgresFact]
    public async Task Update_SavesTheRestAndNamesARunWithoutRoomForTheRole()
    {
        // Pladser::setDeltagerPlads refuses. Fixed 2026-11-21: the previous system skipped the run without telling anyone and still
        // said "Deltageren blev opdateret."
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = await SeedAsync(database, d =>
        {
            AddGame(d, 1, "Fyldt", Wednesday(8));
            AddGame(d, 2, "Ledig", Wednesday(12));
            d.RunSeats.AddRange(Seat(100, 1, 2), Seat(100, 2, 3), Seat(100, 3, 4, RunSeatRole.GameMaster));
        });

        var result = await CreateController(db).Update(1, new UpdateParticipantSeatsDto(
        [
            new ParticipantSeatChoiceDto(100, RunSeatRole.GameMaster),
            new ParticipantSeatChoiceDto(200, RunSeatRole.GameMaster),
        ]));

        AssertResult(result, true, 100);
        var seat = await db.RunSeats.AsNoTracking().SingleAsync(s => s.ParticipantId == 1, TestContext.Current.CancellationToken);
        Assert.Equal(200, seat.RunId);
    }

    [PostgresFact]
    public async Task Update_SaysNothingChangedWhenTheOnlyRunHasNoRoom()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = await SeedAsync(database, d =>
        {
            AddGame(d, 1, "Fyldt", Wednesday(8));
            d.RunSeats.AddRange(Seat(100, 1, 2), Seat(100, 2, 3), Seat(100, 3, 4));
        });

        var result = await CreateController(db).Update(1, new UpdateParticipantSeatsDto([new ParticipantSeatChoiceDto(100, RunSeatRole.Player)]));

        AssertResult(result, false, 100);
        Assert.False(await db.RunSeats.AnyAsync(s => s.ParticipantId == 1, TestContext.Current.CancellationToken));
    }

    [PostgresFact]
    public async Task Update_SaysNothingChangedForTheSameList()
    {
        // Fixed 2026-11-21: the previous system said "Deltageren blev opdateret." here too
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = await SeedAsync(database, d =>
        {
            AddGame(d, 1, "Spil", Wednesday(8));
            d.RunSeats.Add(Seat(100, 1, 1, RunSeatRole.GameMaster));
        });

        var same = await CreateController(db).Update(1, new UpdateParticipantSeatsDto([new ParticipantSeatChoiceDto(100, RunSeatRole.GameMaster)]));
        var nothing = await CreateController(db).Update(2, new UpdateParticipantSeatsDto([]));

        AssertResult(same, false);
        AssertResult(nothing, false);
        Assert.Equal(1, await db.RunSeats.CountAsync(TestContext.Current.CancellationToken));
    }

    [PostgresFact]
    public async Task Update_WithAnEmptyListRemovesEverySeat()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = await SeedAsync(database, d =>
        {
            AddGame(d, 1, "Spil", Wednesday(8));
            d.RunSeats.AddRange(Seat(100, 1, 1), Seat(100, 2, 2));
        });

        var result = await CreateController(db).Update(1, new UpdateParticipantSeatsDto([]));

        AssertResult(result, true);
        Assert.Equal([2], await db.RunSeats.AsNoTracking().Select(s => s.ParticipantId).ToListAsync(TestContext.Current.CancellationToken));
    }

    [PostgresFact]
    public async Task Update_RefusesAnActivityLockedParticipant()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = await SeedAsync(database,
            d =>
            {
                AddGame(d, 1, "Spil", Wednesday(8));
                d.RunSeats.Add(Seat(100, 1, 1));
            },
            p => p.IsActivityLocked = true);

        var result = await CreateController(db).Update(1, new UpdateParticipantSeatsDto([]));

        Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Equal(1, await db.RunSeats.CountAsync(TestContext.Current.CancellationToken));
    }

    [PostgresFact]
    public async Task Update_RefusesUnknownRunsRolesAndRunsListedTwice()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = await SeedAsync(database, d => AddGame(d, 1, "Spil", Wednesday(8)));
        var controller = CreateController(db);

        var unknownRun = await controller.Update(1, new UpdateParticipantSeatsDto([new ParticipantSeatChoiceDto(999, RunSeatRole.Player)]));
        var unknownRole = await controller.Update(1, new UpdateParticipantSeatsDto([new ParticipantSeatChoiceDto(100, (RunSeatRole)7)]));
        var twice = await controller.Update(1, new UpdateParticipantSeatsDto(
            [new ParticipantSeatChoiceDto(100, RunSeatRole.Player), new ParticipantSeatChoiceDto(100, RunSeatRole.GameMaster)]));
        var unknownParticipant = await controller.Update(99, new UpdateParticipantSeatsDto([]));

        Assert.IsType<BadRequestObjectResult>(unknownRun.Result);
        Assert.IsType<BadRequestObjectResult>(unknownRole.Result);
        Assert.IsType<BadRequestObjectResult>(twice.Result);
        Assert.IsType<NotFoundObjectResult>(unknownParticipant.Result);
        Assert.Equal(0, await db.RunSeats.CountAsync(TestContext.Current.CancellationToken));
    }
}
