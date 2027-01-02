using Fastasys.ApiService.Workflows.Programme;
using Fastasys.ApiService.Modules.Activities.Runs;
using Fastasys.ApiService.Modules.Activities.Karma;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.Tests.testHelpers;
using Fastasys.ApiService.Services;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Fastasys.Tests;

// Pins the previous system behaviour of hold/visalle, hold/vis, hold/ajaxcreategroup, hold/edit, hold/slet,
// hold/ajaxdeletegroup and groups/scheduleparticipant.
public class RunsControllerTests
{
    // Wednesday 24 March 2027, 10:00-14:00 in Copenhagen
    private static readonly DateTime Start = new(2027, 3, 24, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime End = Start.AddHours(4);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static RunsController CreateController(FastasysDbContext db) =>
        new(db, NullLogger<RunsController>.Instance, new KarmaService(db), TestRoomFacts.Booking(db), ParticipantModuleTestServices.Resolve<ProgrammeConflicts>(db), new ActivityRunTestServices(db)) { ControllerContext = TeamPlacementTestContext.Create() };

    private static Activity NewActivity(string title = "Testscenarie", bool fillsRoom = true) => new()
    {
        Title = title,
        MinPlayersPerTeam = 3,
        MaxPlayersPerTeam = 5,
        GameMastersPerTeam = 1,
        IsRoomExclusive = fillsRoom
    };

    private static async Task<Schedule> AddScheduleAsync(FastasysDbContext db, Activity? activity = null, DateTime? start = null, DateTime? end = null)
    {
        var schedule = new Schedule { Activity = activity ?? NewActivity(), StartTime = start ?? Start, EndTime = end ?? End };
        db.Schedules.Add(schedule);
        await db.SaveChangesAsync(Ct);
        return schedule;
    }

    private static async Task<List<Room>> AddRoomsAsync(FastasysDbContext db, int count)
    {
        var rooms = Enumerable.Range(1, count).Select(i => new Room { Name = $"Lokale {i}", Location = $"Bygning {i}" }).ToList();
        db.Rooms.AddRange(rooms);
        await db.SaveChangesAsync(Ct);
        return rooms;
    }

    private static async Task<Run> AddRunAsync(FastasysDbContext db, Schedule schedule, Room room, int number = 1)
    {
        var run = new Run { ScheduleId = schedule.Id, RoomId = room.Id, Number = number };
        db.Runs.Add(run);
        await db.SaveChangesAsync(Ct);
        return run;
    }

    private static async Task<Participant> AddParticipantAsync(FastasysDbContext db, string firstName = "Test", string lastName = "Deltager", string nickname = "")
    {
        var participant = new Participant { FirstName = firstName, LastName = lastName, Nickname = nickname };
        db.Participants.Add(participant);
        await db.SaveChangesAsync(Ct);
        return participant;
    }

    private static async Task AddSeatAsync(FastasysDbContext db, Run run, Participant participant, RunSeatRole role, int seatNumber)
    {
        db.RunSeats.Add(new RunSeat { RunId = run.Id, ParticipantId = participant.Id, Role = role, SeatNumber = seatNumber });
        await db.SaveChangesAsync(Ct);
    }

    private static async Task<Run> AddRunWithSeatsAsync(FastasysDbContext db, int players, int gameMasters, Activity? activity = null)
    {
        var schedule = await AddScheduleAsync(db, activity);
        var room = (await AddRoomsAsync(db, 1))[0];
        var run = await AddRunAsync(db, schedule, room);
        var seat = 1;
        for (var i = 0; i < gameMasters; i++)
        {
            await AddSeatAsync(db, run, await AddParticipantAsync(db, "Spil", $"Leder {i}"), RunSeatRole.GameMaster, seat++);
        }
        for (var i = 0; i < players; i++)
        {
            await AddSeatAsync(db, run, await AddParticipantAsync(db, "Spil", $"Ler {i}"), RunSeatRole.Player, seat++);
        }
        return run;
    }

    private static T Value<T>(ActionResult<T> result) where T : class
    {
        if (result.Value != null) return result.Value;
        var objectResult = Assert.IsAssignableFrom<ObjectResult>(result.Result);
        return Assert.IsType<T>(objectResult.Value);
    }

    // ---- Create (hold/ajaxcreategroup) ----

    [PostgresFact]
    public async Task Create_FirstRun_GetsNumberOne_AndUsesSelectedRoom()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var schedule = await AddScheduleAsync(db);
        var rooms = await AddRoomsAsync(db, 3);

        var result = await CreateController(db).Create(new CreateRunDto(schedule.Id, rooms[2].Id));

        Assert.IsType<CreatedAtActionResult>(result.Result);
        var run = Value(result);
        Assert.Equal(1, run.Number);
        Assert.Equal(rooms[2].Id, run.RoomId);
        Assert.Equal(schedule.Id, run.ScheduleId);
        Assert.Empty(run.Seats);
    }

    [PostgresFact]
    public async Task Create_NumberIsHighestPlusOne_GapsAreNotReused()
    {
        // The previous system Hold::getNextHoldnummer uses MAX(holdnummer) + 1
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var activity = NewActivity(fillsRoom: false);
        var schedule = await AddScheduleAsync(db, activity);
        var room = (await AddRoomsAsync(db, 1))[0];
        await AddRunAsync(db, schedule, room, number: 1);
        await AddRunAsync(db, schedule, room, number: 3);

        var run = Value(await CreateController(db).Create(new CreateRunDto(schedule.Id, room.Id)));

        Assert.Equal(4, run.Number);
    }

    [PostgresFact]
    public async Task Create_NumbersAreCountedPerSchedule()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var activity = NewActivity();
        var first = await AddScheduleAsync(db, activity);
        var second = await AddScheduleAsync(db, activity, Start.AddDays(1), End.AddDays(1));
        var rooms = await AddRoomsAsync(db, 2);
        await AddRunAsync(db, first, rooms[0], number: 1);
        await AddRunAsync(db, first, rooms[1], number: 2);

        var run = Value(await CreateController(db).Create(new CreateRunDto(second.Id, rooms[1].Id)));

        Assert.Equal(1, run.Number);
    }

    [PostgresFact]
    public async Task Create_UsesExplicitAvailableRoomDespiteOtherRoomBeingBooked()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var rooms = await AddRoomsAsync(db, 2);
        var other = await AddScheduleAsync(db, NewActivity("Andet scenarie"), Start.AddHours(2), End.AddHours(2));
        await AddRunAsync(db, other, rooms[0]);
        var schedule = await AddScheduleAsync(db);

        var run = Value(await CreateController(db).Create(new CreateRunDto(schedule.Id, rooms[1].Id)));

        Assert.Equal(rooms[1].Id, run.RoomId);
    }

    [PostgresFact]
    public async Task Create_UsesRoomBookedOutsideTheSchedule()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var rooms = await AddRoomsAsync(db, 2);
        var earlier = await AddScheduleAsync(db, NewActivity("Formiddag"), Start.AddHours(-4), Start);
        await AddRunAsync(db, earlier, rooms[0]);
        var schedule = await AddScheduleAsync(db);

        var run = Value(await CreateController(db).Create(new CreateRunDto(schedule.Id, rooms[0].Id)));

        Assert.Equal(rooms[0].Id, run.RoomId);
    }

    [PostgresFact]
    public async Task Create_SharesRoomWhenNeitherActivityFillsIt()
    {
        // The previous system: lokale_eksklusiv = nej on both activities lets them use the same room at the same time
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var rooms = await AddRoomsAsync(db, 2);
        var other = await AddScheduleAsync(db, NewActivity("Brætspil", fillsRoom: false));
        await AddRunAsync(db, other, rooms[0]);
        var schedule = await AddScheduleAsync(db, NewActivity("Mere brætspil", fillsRoom: false));

        var run = Value(await CreateController(db).Create(new CreateRunDto(schedule.Id, rooms[0].Id)));

        Assert.Equal(rooms[0].Id, run.RoomId);
    }

    [PostgresFact]
    public async Task Create_SelectedRoomBookedAfterListing_ReturnsConflictWithoutFallingBack()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var rooms = await AddRoomsAsync(db, 2);
        var schedule = await AddScheduleAsync(db);
        var controller = CreateController(db);
        var available = Assert.IsType<OkObjectResult>((await controller.GetAvailableRoomsForSchedule(schedule.Id)).Result);
        Assert.Contains(Assert.IsAssignableFrom<IEnumerable<RunRoomDto>>(available.Value), option => option.Id == rooms[0].Id);
        await AddRunAsync(db, schedule, rooms[0]);

        var result = await CreateController(db).Create(new CreateRunDto(schedule.Id, rooms[0].Id));

        Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Single(db.Runs);
    }

    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Create_ValidatesTeamAndSharedContinuationRooms(bool useSharedRoom)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var rooms = await AddRoomsAsync(db, 3);
        var schedule = await AddScheduleAsync(db);
        var continuationStart = End.AddHours(2);
        schedule.AdditionalBlocks.Add(new ScheduleBlock
        {
            StartTime = continuationStart,
            EndTime = continuationStart.AddHours(2),
            RoomId = useSharedRoom ? rooms[2].Id : null,
        });
        var unrelated = await AddScheduleAsync(db, start: continuationStart, end: continuationStart.AddHours(2));
        // A booking in the gap must not block room 1.
        var gap = await AddScheduleAsync(db, start: End, end: continuationStart);
        await AddRunAsync(db, gap, rooms[0]);
        await AddRunAsync(db, unrelated, rooms[useSharedRoom ? 2 : 1]);
        var controller = CreateController(db);
        var choices = Assert.IsType<OkObjectResult>((await controller.GetAvailableRoomsForSchedule(schedule.Id)).Result);
        var available = Assert.IsAssignableFrom<IEnumerable<RunRoomDto>>(choices.Value).Select(option => option.Id);
        if (useSharedRoom)
            Assert.Empty(available);
        else
            Assert.Equal(new[] { rooms[0].Id, rooms[2].Id }, available.Order());

        var unavailableRoom = useSharedRoom ? rooms[0] : rooms[1];
        Assert.IsType<ConflictObjectResult>((await controller.Create(new CreateRunDto(schedule.Id, unavailableRoom.Id))).Result);
        Assert.DoesNotContain(db.Runs, run => run.ScheduleId == schedule.Id);

        if (useSharedRoom)
        {
            unrelated.CancelledAt = DateTime.UtcNow;
            await db.SaveChangesAsync(Ct);
        }

        Assert.IsType<CreatedAtActionResult>((await controller.Create(new CreateRunDto(schedule.Id, rooms[0].Id))).Result);
        if (useSharedRoom)
            Assert.IsType<CreatedAtActionResult>((await controller.Create(new CreateRunDto(schedule.Id, rooms[1].Id))).Result);
    }

    [PostgresFact]
    public async Task Create_WithoutAValidRoom_ReturnsBadRequest()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var schedule = await AddScheduleAsync(db);

        var result = await CreateController(db).Create(new CreateRunDto(schedule.Id, 0));

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [PostgresFact]
    public async Task Create_UnknownSchedule_ReturnsNotFound()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        await AddRoomsAsync(db, 1);

        var result = await CreateController(db).Create(new CreateRunDto(999, 1));

        Assert.IsType<NotFoundObjectResult>(result.Result);
        Assert.Empty(db.Runs);
    }

    // ---- Get (hold/vis) and GetAll (hold/visalle) ----

    [PostgresFact]
    public async Task Get_ShowsActivityTimeRoomAndSeatsBySeatNumber()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var activity = NewActivity("Visningstest");
        var schedule = await AddScheduleAsync(db, activity);
        var room = (await AddRoomsAsync(db, 1))[0];
        var run = await AddRunAsync(db, schedule, room, number: 2);
        var player = await AddParticipantAsync(db, "Anna", "Spiller", nickname: "Kaldenavn");
        var gameMaster = await AddParticipantAsync(db, "Bo", "Leder");
        await AddSeatAsync(db, run, player, RunSeatRole.Player, 2);
        await AddSeatAsync(db, run, gameMaster, RunSeatRole.GameMaster, 1);

        var dto = Value(await CreateController(db).Get(run.Id));

        Assert.Equal(run.Id, dto.Id);
        Assert.Equal(2, dto.Number);
        Assert.Equal(activity.Id, dto.ActivityId);
        Assert.Equal("Visningstest", dto.ActivityTitle);
        Assert.Equal(Start, dto.StartTime);
        Assert.Equal(End, dto.EndTime);
        Assert.Equal(room.Id, dto.RoomId);
        Assert.Equal("Lokale 1", dto.RoomName);
        Assert.Collection(dto.Seats,
            seat =>
            {
                Assert.Equal(gameMaster.Id, seat.ParticipantId);
                Assert.Equal("Bo Leder", seat.ParticipantName);
                Assert.Equal(RunSeatRole.GameMaster, seat.Role);
            },
            seat =>
            {
                Assert.Equal(player.Id, seat.ParticipantId);
                // The chosen name (agreed 2026-11-21); the previous system shows fornavn and efternavn
                Assert.Equal("Kaldenavn", seat.ParticipantName);
                Assert.Equal(RunSeatRole.Player, seat.Role);
            });
    }

    [PostgresFact]
    public async Task Get_KarmaIsZeroWithoutContributingInputs()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var run = await AddRunWithSeatsAsync(db, players: 1, gameMasters: 0);

        var dto = Value(await CreateController(db).Get(run.Id));

        Assert.Equal(0, Assert.Single(dto.Seats).Karma);
    }

    [PostgresTheory]
    // Activity: min 3, max 5 players, 1 game master
    [InlineData(0, 0, true, true, true)]
    [InlineData(2, 1, true, false, true)]
    [InlineData(3, 0, false, true, true)]
    [InlineData(3, 1, false, false, true)]
    [InlineData(5, 1, false, false, false)]
    public async Task Get_MissingFlagsAreComputedFromSeats(int players, int gameMasters, bool needsPlayers, bool needsGameMasters, bool canUsePlayers)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var run = await AddRunWithSeatsAsync(db, players, gameMasters);

        var dto = Value(await CreateController(db).Get(run.Id));

        Assert.Equal(needsPlayers, dto.NeedsPlayers);
        Assert.Equal(needsGameMasters, dto.NeedsGameMasters);
        Assert.Equal(canUsePlayers, dto.CanUsePlayers);
    }

    [PostgresFact]
    public async Task Get_ActivityWithoutGameMasters_NeverMissesGameMasters()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var activity = NewActivity();
        activity.GameMastersPerTeam = 0;
        var run = await AddRunWithSeatsAsync(db, players: 0, gameMasters: 0, activity);

        var dto = Value(await CreateController(db).Get(run.Id));

        Assert.False(dto.NeedsGameMasters);
    }

    [PostgresFact]
    public async Task Get_UnknownId_ReturnsNotFound()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);

        var result = await CreateController(db).Get(999);

        Assert.IsType<NotFoundObjectResult>(result.Result);
    }

    [PostgresFact]
    public async Task GetAll_ListsEveryRunInIdOrder_WithMissingFlags()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var full = await AddRunWithSeatsAsync(db, players: 3, gameMasters: 1, NewActivity("Fyldt"));
        var empty = await AddRunWithSeatsAsync(db, players: 0, gameMasters: 0, NewActivity("Tomt"));

        var result = await CreateController(db).GetAll();

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var runs = Assert.IsAssignableFrom<IEnumerable<RunSummaryDto>>(ok.Value).ToList();
        Assert.Equal(new[] { full.Id, empty.Id }, runs.Select(r => r.Id));
        Assert.Equal("Fyldt", runs[0].ActivityTitle);
        Assert.Equal(3, runs[0].PlayerCount);
        Assert.Equal(1, runs[0].GameMasterCount);
        Assert.Equal(0, runs[1].PlayerCount);
        Assert.Equal(0, runs[1].GameMasterCount);
        Assert.False(runs[0].NeedsPlayers);
        Assert.False(runs[0].NeedsGameMasters);
        Assert.Equal("Tomt", runs[1].ActivityTitle);
        Assert.True(runs[1].NeedsPlayers);
        Assert.True(runs[1].NeedsGameMasters);
        Assert.Equal(Start, runs[1].StartTime);
        Assert.Equal("Lokale 1", runs[1].RoomName);
    }

    [PostgresFact]
    public async Task GetAll_IncludesTheActivityType_SoTheListCanBeFiltered()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var scenario = NewActivity("Scenarie");
        scenario.Type = ActivityType.Scenario;
        var boardGame = NewActivity("Brætspil");
        boardGame.Type = ActivityType.BoardGame;
        await AddRunWithSeatsAsync(db, players: 0, gameMasters: 0, scenario);
        await AddRunWithSeatsAsync(db, players: 0, gameMasters: 0, boardGame);

        var result = await CreateController(db).GetAll();

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var runs = Assert.IsAssignableFrom<IEnumerable<RunSummaryDto>>(ok.Value).ToList();
        Assert.Equal(new[] { ActivityType.Scenario, ActivityType.BoardGame }, runs.Select(r => r.ActivityType));
    }

    // ---- Seats (groups/scheduleparticipant) ----

    [PostgresFact]
    public async Task CreateSeat_AddsParticipant_InFirstFreeSeatNumber()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var run = await AddRunWithSeatsAsync(db, players: 0, gameMasters: 0);
        var first = await AddParticipantAsync(db, "Første", "Deltager");
        var third = await AddParticipantAsync(db, "Tredje", "Deltager");
        await AddSeatAsync(db, run, first, RunSeatRole.Player, 1);
        await AddSeatAsync(db, run, third, RunSeatRole.Player, 3);
        var newcomer = await AddParticipantAsync(db, "Ny", "Deltager");

        var dto = Value(await CreateController(db).CreateSeat(run.Id, new CreateRunSeatDto(newcomer.Id, RunSeatRole.Player)));

        var seat = dto.Seats.Single(s => s.ParticipantId == newcomer.Id);
        Assert.Equal(2, seat.SeatNumber);
        Assert.Equal(RunSeatRole.Player, seat.Role);
        Assert.Equal(3, db.RunSeats.Count());
    }

    [PostgresFact]
    public async Task CreateSeat_UpdatesMissingFlags()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var run = await AddRunWithSeatsAsync(db, players: 3, gameMasters: 0);
        var gameMaster = await AddParticipantAsync(db);

        var dto = Value(await CreateController(db).CreateSeat(run.Id, new CreateRunSeatDto(gameMaster.Id, RunSeatRole.GameMaster)));

        Assert.False(dto.NeedsGameMasters);
        Assert.False(dto.NeedsPlayers);
    }

    [PostgresFact]
    public async Task CreateSeat_PlayerAboveMinimum_IsAllowedUpToMaximum()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var run = await AddRunWithSeatsAsync(db, players: 4, gameMasters: 1);
        var player = await AddParticipantAsync(db);

        var result = await CreateController(db).CreateSeat(run.Id, new CreateRunSeatDto(player.Id, RunSeatRole.Player));

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal(6, db.RunSeats.Count());
    }

    [PostgresFact]
    public async Task CreateSeat_PlayerOnFullRun_IsRefused()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var run = await AddRunWithSeatsAsync(db, players: 5, gameMasters: 0);
        var player = await AddParticipantAsync(db);

        var result = await CreateController(db).CreateSeat(run.Id, new CreateRunSeatDto(player.Id, RunSeatRole.Player));

        Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Equal(5, db.RunSeats.Count());
    }

    [PostgresFact]
    public async Task CreateSeat_GameMasterWhenEnoughGameMasters_IsRefused()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var run = await AddRunWithSeatsAsync(db, players: 0, gameMasters: 1);
        var gameMaster = await AddParticipantAsync(db);

        var result = await CreateController(db).CreateSeat(run.Id, new CreateRunSeatDto(gameMaster.Id, RunSeatRole.GameMaster));

        Assert.IsType<ConflictObjectResult>(result.Result);
    }

    [PostgresFact]
    public async Task CreateSeat_GameMasterOnActivityWithoutGameMasters_IsRefused()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var activity = NewActivity();
        activity.GameMastersPerTeam = 0;
        var run = await AddRunWithSeatsAsync(db, players: 0, gameMasters: 0, activity);
        var gameMaster = await AddParticipantAsync(db);

        var result = await CreateController(db).CreateSeat(run.Id, new CreateRunSeatDto(gameMaster.Id, RunSeatRole.GameMaster));

        Assert.IsType<ConflictObjectResult>(result.Result);
    }

    [PostgresFact]
    public async Task CreateSeat_ParticipantAlreadyOnRun_IsRefused()
    {
        // The previous system pladser has a unique key on (hold_id, deltager_id), also across roles
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var run = await AddRunWithSeatsAsync(db, players: 0, gameMasters: 0);
        var participant = await AddParticipantAsync(db);
        await AddSeatAsync(db, run, participant, RunSeatRole.Player, 1);

        var result = await CreateController(db).CreateSeat(run.Id, new CreateRunSeatDto(participant.Id, RunSeatRole.GameMaster));

        Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Single(db.RunSeats);
    }

    [PostgresFact]
    public async Task CreateSeat_ParticipantOnAnotherRunOfTheSameSchedule_IsAllowed()
    {
        // The previous system doesn't check this on the server; the drag-and-drop page moves participants between teams
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var schedule = await AddScheduleAsync(db, NewActivity(fillsRoom: false));
        var room = (await AddRoomsAsync(db, 1))[0];
        var firstRun = await AddRunAsync(db, schedule, room, number: 1);
        var secondRun = await AddRunAsync(db, schedule, room, number: 2);
        var participant = await AddParticipantAsync(db);
        await AddSeatAsync(db, firstRun, participant, RunSeatRole.Player, 1);

        var result = await CreateController(db).CreateSeat(secondRun.Id, new CreateRunSeatDto(participant.Id, RunSeatRole.Player));

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal(2, db.RunSeats.Count(s => s.ParticipantId == participant.Id));
    }

    [PostgresFact]
    public async Task JuniorDayAssignmentRequiresWishAndAllowsDifferentGamesOnlyAtSeparateTimes()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        await using var owner = new Fastasys.Modules.Activities.Persistence.ActivitiesDbContext(database.ActivitiesOptions);
        var game = NewActivity("Junior RPG");
        game.Type = ActivityType.Junior;
        game.IsReplayable = true;
        game.IsTimeExclusive = false;
        var secondGame = NewActivity("Another RPG");
        secondGame.Type = ActivityType.Junior;
        var morning = await AddScheduleAsync(db, game, Start, Start.AddHours(2));
        var afternoon = await AddScheduleAsync(db, game, Start.AddHours(3), Start.AddHours(5));
        var secondMorning = await AddScheduleAsync(db, secondGame, Start, Start.AddHours(2));
        var secondAfternoon = await AddScheduleAsync(db, secondGame, Start.AddHours(3), Start.AddHours(5));
        var operations = new Fastasys.Modules.Activities.JuniorSignup.JuniorSignupGroupOperations(owner);
        var day = DateOnly.FromDateTime(Start);
        var settings = new JuniorSignupDaySettings(day, day, 0);
        Assert.Equal(JuniorSignupGroupStatus.Invalid, (await operations.SaveAsync(game.Id, day, new([morning.Id], 10), settings, Ct)).Status);
        Assert.Equal(JuniorSignupGroupStatus.Saved, (await operations.SaveAsync(game.Id, day, new([morning.Id, afternoon.Id], 10), settings, Ct)).Status);
        Assert.Equal(JuniorSignupGroupStatus.Saved, (await operations.SaveAsync(secondGame.Id, day, new([secondMorning.Id, secondAfternoon.Id], 10), settings, Ct)).Status);
        var groups = await owner.JuniorSignupGroups.ToListAsync(Ct);
        var person = await AddParticipantAsync(db);
        var room = (await AddRoomsAsync(db, 1))[0];
        var am = await AddRunAsync(db, morning, room);
        var pm = await AddRunAsync(db, afternoon, room);
        var am2 = await AddRunAsync(db, secondMorning, room);
        var pm2 = await AddRunAsync(db, secondAfternoon, room);
        var controller = CreateController(db);
        var request = new CreateRunSeatDto(person.Id, RunSeatRole.Player);
        Assert.IsType<ConflictObjectResult>((await controller.CreateSeat(am.Id, request)).Result);
        owner.JuniorSignupGroupWishes.AddRange(groups.Select(group => new Fastasys.Modules.Activities.Persistence.JuniorSignupGroupWish
        {
            GroupId = group.Id,
            ParticipantId = person.Id,
            Role = RunSeatRole.Player,
            Priority = 1
        }));
        await owner.SaveChangesAsync(Ct);
        Assert.IsType<OkObjectResult>((await controller.CreateSeat(am.Id, request)).Result);
        Assert.IsType<ConflictObjectResult>((await controller.CreateSeat(pm.Id, request)).Result);
        Assert.IsType<ConflictObjectResult>((await controller.CreateSeat(am2.Id, request)).Result);
        Assert.IsType<OkObjectResult>((await controller.CreateSeat(pm2.Id, request)).Result);
        Assert.Equal(new[] { am.Id, pm2.Id }.Order(), await db.RunSeats.AsNoTracking().Where(seat => seat.ParticipantId == person.Id).OrderBy(seat => seat.RunId).Select(seat => seat.RunId).ToArrayAsync(Ct));
        Assert.Equal(2, await db.JuniorSignupGroupWishes.CountAsync(wish => wish.ParticipantId == person.Id, Ct));
        Assert.Equal(JuniorSignupGroupStatus.Conflict, (await operations.RemoveAsync(game.Id, day, settings, Ct)).Status);
    }

    [PostgresTheory]
    [InlineData("valid", true)]
    [InlineData("no wish", false)]
    [InlineData("wrong role", false)]
    [InlineData("annulled", false)]
    [InlineData("locked", false)]
    [InlineData("already seated", false)]
    [InlineData("busy", false)]
    [InlineData("cancelled overlap", true)]
    [InlineData("cancelled schedule", false)]
    public async Task AssignFromWishlist_RequiresAStillEligibleSignup(string mode, bool canAssign)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var activity = NewActivity();
        activity.IsTimeExclusive = true;
        var schedule = await AddScheduleAsync(db, activity);
        var room = (await AddRoomsAsync(db, 1))[0];
        var run = await AddRunAsync(db, schedule, room);
        var participant = await AddParticipantAsync(db);
        participant.IsAnnulled = mode == "annulled";
        participant.IsActivityLocked = mode == "locked";
        if (mode != "no wish")
        {
            db.ScheduleSignups.Add(new ScheduleSignup
            {
                ParticipantId = participant.Id,
                ScheduleId = schedule.Id,
                Role = mode == "wrong role" ? RunSeatRole.GameMaster : RunSeatRole.Player,
                Priority = 1,
            });
        }

        if (mode == "already seated")
        {
            var otherRun = await AddRunAsync(db, schedule, room, number: 2);
            await AddSeatAsync(db, otherRun, participant, RunSeatRole.Player, 1);
        }
        if (mode is "busy" or "cancelled overlap")
        {
            var otherActivity = NewActivity();
            otherActivity.IsTimeExclusive = true;
            var other = await AddScheduleAsync(db, otherActivity);
            if (mode == "cancelled overlap")
                other.CancelledAt = DateTimeOffset.UtcNow;
            var otherRun = await AddRunAsync(db, other, room);
            await AddSeatAsync(db, otherRun, participant, RunSeatRole.Player, 1);
        }
        if (mode == "cancelled schedule")
            schedule.CancelledAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(Ct);

        var result = await CreateController(db).CreateSeat(
            run.Id, new CreateRunSeatDto(participant.Id, RunSeatRole.Player, RequireEligibleSignup: true));

        if (canAssign)
            Assert.IsType<OkObjectResult>(result.Result);
        else
            Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Equal(canAssign, await db.RunSeats.AnyAsync(s => s.RunId == run.Id, Ct));
    }

    [PostgresFact]
    public async Task CreateSeat_UnknownParticipant_ReturnsNotFound()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var run = await AddRunWithSeatsAsync(db, players: 0, gameMasters: 0);

        var result = await CreateController(db).CreateSeat(run.Id, new CreateRunSeatDto(999, RunSeatRole.Player));

        Assert.IsType<NotFoundObjectResult>(result.Result);
    }

    [PostgresFact]
    public async Task CreateSeat_UnknownRun_ReturnsNotFound()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var participant = await AddParticipantAsync(db);

        var result = await CreateController(db).CreateSeat(999, new CreateRunSeatDto(participant.Id, RunSeatRole.Player));

        Assert.IsType<NotFoundObjectResult>(result.Result);
    }

    [PostgresFact]
    public async Task CreateSeat_UndefinedRole_ReturnsBadRequest()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var run = await AddRunWithSeatsAsync(db, players: 0, gameMasters: 0);
        var participant = await AddParticipantAsync(db);

        var result = await CreateController(db).CreateSeat(run.Id, new CreateRunSeatDto(participant.Id, (RunSeatRole)7));

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Empty(db.RunSeats);
    }

    [PostgresTheory]
    [InlineData(RunSeatRole.Player, RunSeatRole.GameMaster)]
    [InlineData(RunSeatRole.GameMaster, RunSeatRole.Player)]
    public async Task PickerCanAssignADifferentRoleWithoutChangingTheSignup(RunSeatRole signupRole, RunSeatRole role)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var run = await AddRunWithSeatsAsync(db, 0, 0);
        var participant = await AddParticipantAsync(db);
        db.ScheduleSignups.Add(
            new ScheduleSignup
            {
                ParticipantId = participant.Id,
                ScheduleId = run.ScheduleId,
                Role = signupRole,
                Priority = 1,
            }
        );
        await db.SaveChangesAsync(Ct);

        var assigned = Value(
            await CreateController(db)
                .CreateSeat(
                    run.Id,
                    new CreateRunSeatDto(participant.Id, role, RequireEligibleSignup: true, SignupRole: signupRole)
                )
        );

        Assert.Equal(role, Assert.Single(assigned.Seats).Role);
        Assert.Equal(signupRole, (await db.ScheduleSignups.SingleAsync(Ct)).Role);
    }

    [PostgresFact]
    public async Task PromoteToGameMaster_ChangesTheExistingSeatInPlace_AndPreservesSignup()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var run = await AddRunWithSeatsAsync(db, 1, 0);
        var oldSeat = await db.RunSeats.AsNoTracking().SingleAsync(Ct);
        db.ScheduleSignups.Add(
            new ScheduleSignup
            {
                ParticipantId = oldSeat.ParticipantId,
                ScheduleId = run.ScheduleId,
                Role = RunSeatRole.Player,
                Priority = 1,
            }
        );
        await db.SaveChangesAsync(Ct);
        var controller = CreateController(db);

        var updated = Value(await controller.PromoteToGameMaster(run.Id, oldSeat.ParticipantId));
        Assert.False(updated.NeedsGameMasters);
        var seat = Assert.Single(updated.Seats);
        Assert.Equal(RunSeatRole.GameMaster, seat.Role);
        Assert.Equal(oldSeat.ParticipantId, seat.ParticipantId);
        Assert.Equal(oldSeat.SeatNumber, seat.SeatNumber);
        Assert.Equal(RunSeatRole.Player, (await db.ScheduleSignups.SingleAsync(Ct)).Role);

        var repeated = Value(await controller.PromoteToGameMaster(run.Id, oldSeat.ParticipantId));
        Assert.Equal(seat, Assert.Single(repeated.Seats));
    }

    [PostgresTheory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task PromoteToGameMaster_RefusesFullOrCancelledTeam(bool hasGameMaster, bool cancelled)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var run = await AddRunWithSeatsAsync(db, 1, hasGameMaster ? 1 : 0);
        if (cancelled)
        {
            run.Schedule.CancelledAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(Ct);
        }
        var player = await db.RunSeats.SingleAsync(s => s.Role == RunSeatRole.Player, Ct);
        var result = await CreateController(db).PromoteToGameMaster(run.Id, player.ParticipantId);

        Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Equal(RunSeatRole.Player, player.Role);
    }

    [PostgresFact]
    public async Task PromoteToGameMaster_CanSwapWithAnExplicitIncumbentWithoutChangingSeatsOrWishes()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var activity = NewActivity();
        activity.GameMastersPerTeam = 2;
        var run = await AddRunWithSeatsAsync(db, 1, 2, activity);
        var before = await db.RunSeats.AsNoTracking().OrderBy(seat => seat.SeatNumber).ToListAsync(Ct);
        var incumbent = before[1];
        var player = before[2];
        db.ScheduleSignups.AddRange(before.Select(seat => new ScheduleSignup
        {
            ParticipantId = seat.ParticipantId,
            ScheduleId = run.ScheduleId,
            Role = seat.Role,
            Priority = 1,
        }));
        await db.SaveChangesAsync(Ct);

        var updated = Value(await CreateController(db).PromoteToGameMaster(run.Id, player.ParticipantId, incumbent.ParticipantId));

        Assert.Equal(before.Select(seat => (seat.SeatNumber, seat.ParticipantId)),
            updated.Seats.Select(seat => (seat.SeatNumber, seat.ParticipantId)));
        Assert.Equal(new[] { RunSeatRole.GameMaster, RunSeatRole.Player, RunSeatRole.GameMaster },
            updated.Seats.Select(seat => seat.Role));
        var after = await db.ScheduleSignups.AsNoTracking().ToDictionaryAsync(signup => signup.ParticipantId, signup => signup.Role, Ct);
        Assert.All(before, seat => Assert.Equal(seat.Role, after[seat.ParticipantId]));
    }

    [PostgresTheory]
    [InlineData("other team")]
    [InlineData("same person")]
    [InlineData("already promoted")]
    [InlineData("no capacity")]
    [InlineData("vacancy")]
    public async Task PromoteToGameMaster_RefusesStaleOrOutOfScopeSwaps(string mode)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var activity = NewActivity();
        var run = await AddRunWithSeatsAsync(db, 1, 1, activity);
        var membership = await db.RunSeats.OrderBy(seat => seat.SeatNumber).ToListAsync(Ct);
        var target = membership[1].ParticipantId;
        var incumbent = membership[0].ParticipantId;
        if (mode == "other team")
        {
            var other = await AddRunWithSeatsAsync(db, 0, 1);
            incumbent = (await db.RunSeats.SingleAsync(seat => seat.RunId == other.Id, Ct)).ParticipantId;
        }
        else if (mode == "same person")
            incumbent = target;
        else if (mode == "already promoted")
            target = incumbent;
        else
        {
            activity.GameMastersPerTeam = mode == "vacancy" ? 2 : 0;
            await db.SaveChangesAsync(Ct);
        }

        Assert.IsType<ConflictObjectResult>((await CreateController(db).PromoteToGameMaster(run.Id, target, incumbent)).Result);
        Assert.Equal(new[] { RunSeatRole.GameMaster, RunSeatRole.Player }, membership.Select(seat => seat.Role));
    }

    [PostgresFact]
    public async Task DeleteSeat_RemovesParticipant_AndUpdatesMissingFlags()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var run = await AddRunWithSeatsAsync(db, players: 3, gameMasters: 0);
        var leaving = db.RunSeats.First(s => s.RunId == run.Id).ParticipantId;

        var dto = Value(await CreateController(db).DeleteSeat(run.Id, leaving));

        Assert.DoesNotContain(dto.Seats, s => s.ParticipantId == leaving);
        Assert.True(dto.NeedsPlayers);
        Assert.Equal(2, db.RunSeats.Count());
    }

    [PostgresFact]
    public async Task DeleteSeat_ParticipantNotOnRun_IsNotAnError()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var run = await AddRunWithSeatsAsync(db, players: 1, gameMasters: 0);
        var outsider = await AddParticipantAsync(db);

        var result = await CreateController(db).DeleteSeat(run.Id, outsider.Id);

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.Single(db.RunSeats);
    }

    [PostgresFact]
    public async Task DeleteSeat_UnknownParticipant_ReturnsNotFound()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var run = await AddRunWithSeatsAsync(db, players: 1, gameMasters: 0);

        var result = await CreateController(db).DeleteSeat(run.Id, 999);

        Assert.IsType<NotFoundObjectResult>(result.Result);
        Assert.Single(db.RunSeats);
    }

    // ---- Update (hold/edit) ----

    [PostgresFact]
    public async Task GetAvailableRooms_ListsCurrentRoomFirst_ThenFreeRoomsInIdOrder()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var rooms = await AddRoomsAsync(db, 4);
        var other = await AddScheduleAsync(db, NewActivity("Optager lokale 2"));
        await AddRunAsync(db, other, rooms[1]);
        var schedule = await AddScheduleAsync(db);
        var run = await AddRunAsync(db, schedule, rooms[2]);

        var result = await CreateController(db).GetAvailableRooms(run.Id);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var ids = Assert.IsAssignableFrom<IEnumerable<RunRoomDto>>(ok.Value).Select(r => r.Id);
        Assert.Equal(new[] { rooms[2].Id, rooms[0].Id, rooms[3].Id }, ids);
    }

    [PostgresFact]
    public async Task GetAvailableRooms_ListsCurrentRoomOnce_WhenActivityDoesNotFillIt()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var rooms = await AddRoomsAsync(db, 2);
        var schedule = await AddScheduleAsync(db, NewActivity(fillsRoom: false));
        var run = await AddRunAsync(db, schedule, rooms[0]);

        var result = await CreateController(db).GetAvailableRooms(run.Id);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var ids = Assert.IsAssignableFrom<IEnumerable<RunRoomDto>>(ok.Value).Select(r => r.Id);
        Assert.Equal(new[] { rooms[0].Id, rooms[1].Id }, ids);
    }

    [PostgresFact]
    public async Task Update_MovesRunToFreeRoom()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var rooms = await AddRoomsAsync(db, 2);
        var schedule = await AddScheduleAsync(db);
        var run = await AddRunAsync(db, schedule, rooms[0]);

        var dto = Value(await CreateController(db).Update(run.Id, new UpdateRunDto(rooms[1].Id)));

        Assert.Equal(rooms[1].Id, dto.RoomId);
        Assert.Equal(rooms[1].Id, (await db.Runs.AsNoTracking().SingleAsync(Ct)).RoomId);
    }

    [PostgresFact]
    public async Task Update_KeepingTheCurrentRoom_IsAllowed()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var room = (await AddRoomsAsync(db, 1))[0];
        var schedule = await AddScheduleAsync(db);
        var run = await AddRunAsync(db, schedule, room);

        var result = await CreateController(db).Update(run.Id, new UpdateRunDto(room.Id));

        Assert.IsType<OkObjectResult>(result.Result);
    }

    [PostgresFact]
    public async Task Update_OccupiedRoom_IsRefused()
    {
        // The previous system only offers free rooms in the form; Fastasys also checks it on the server
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var rooms = await AddRoomsAsync(db, 2);
        var other = await AddScheduleAsync(db, NewActivity("Optager lokale 2"));
        await AddRunAsync(db, other, rooms[1]);
        var schedule = await AddScheduleAsync(db);
        var run = await AddRunAsync(db, schedule, rooms[0]);

        var result = await CreateController(db).Update(run.Id, new UpdateRunDto(rooms[1].Id));

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal(rooms[0].Id, (await db.Runs.AsNoTracking().SingleAsync(r => r.Id == run.Id, Ct)).RoomId);
    }

    [PostgresFact]
    public async Task Update_UnknownRoom_IsRefused()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var room = (await AddRoomsAsync(db, 1))[0];
        var schedule = await AddScheduleAsync(db);
        var run = await AddRunAsync(db, schedule, room);

        var result = await CreateController(db).Update(run.Id, new UpdateRunDto(999));

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [PostgresFact]
    public async Task Update_UnknownRun_ReturnsNotFound()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var room = (await AddRoomsAsync(db, 1))[0];

        var result = await CreateController(db).Update(999, new UpdateRunDto(room.Id));

        Assert.IsType<NotFoundObjectResult>(result.Result);
    }

    // ---- Delete (hold/slet, hold/ajaxdeletegroup) ----

    [PostgresFact]
    public async Task Delete_EmptyRun_IsRemoved()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var run = await AddRunWithSeatsAsync(db, players: 0, gameMasters: 0);

        var result = await CreateController(db).Delete(run.Id);

        Assert.IsType<OkObjectResult>(result);
        Assert.Empty(db.Runs);
    }

    [PostgresFact]
    public async Task Delete_RunWithParticipants_WithoutRemovingThem_IsRefused()
    {
        // The previous system: without "override" the seats' foreign key makes the delete fail
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var run = await AddRunWithSeatsAsync(db, players: 2, gameMasters: 1);

        var result = await CreateController(db).Delete(run.Id);

        Assert.IsType<ConflictObjectResult>(result);
        Assert.Single(db.Runs);
        Assert.Equal(3, db.RunSeats.Count());
    }

    [PostgresFact]
    public async Task Delete_RunWithParticipants_RemovingThem_DeletesSeatsAndRun()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var run = await AddRunWithSeatsAsync(db, players: 2, gameMasters: 1);
        var participants = db.Participants.Count();

        var result = await CreateController(db).Delete(run.Id, removeParticipants: true);

        Assert.IsType<OkObjectResult>(result);
        Assert.Empty(db.Runs);
        Assert.Empty(db.RunSeats);
        Assert.Equal(participants, db.Participants.Count());
    }

    [PostgresFact]
    public async Task Delete_UnknownId_ReturnsNotFound()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);

        var result = await CreateController(db).Delete(999);

        Assert.IsType<NotFoundObjectResult>(result);
    }
}
