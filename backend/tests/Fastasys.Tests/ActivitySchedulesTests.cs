using Fastasys.Modules.Voting.Persistence;
using Fastasys.ApiService.Workflows.Programme;
using Fastasys.ApiService.Modules.Activities.Karma;
using Fastasys.ApiService.Modules.Activities.Catalog;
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

// Pins the previous system behaviour of aktivitet/opretafvikling, aktivitet/editafvikling, aktivitet/sletafvikling and the
// schedules (afviklinger) on aktivitet/vis.
public class ActivitySchedulesTests
{
    // Wednesday 24 March 2027, 10:00-14:00 in Copenhagen (UTC+1)
    private static readonly DateTimeOffset Start = new(2027, 3, 24, 10, 0, 0, TimeSpan.FromHours(1));
    private static readonly DateTimeOffset End = Start.AddHours(4);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ActivitiesController CreateController(FastasysDbContext db) =>
        new(db, NullLogger<ActivitiesController>.Instance, new KarmaService(db), TestRoomFacts.Booking(db), ParticipantModuleTestServices.Resolve<IActivityScheduleReferences>(db), ParticipantModuleTestServices.Resolve<ProgrammeConflicts>(db), ActivityModuleTestServices.Catalog(db), ActivityModuleTestServices.Schedules(db));

    private static async Task<Activity> AddActivityAsync(FastasysDbContext db, string title = "Testscenarie")
    {
        var activity = new Activity { Title = title, MinPlayersPerTeam = 3, MaxPlayersPerTeam = 5, GameMastersPerTeam = 1 };
        db.Activities.Add(activity);
        await db.SaveChangesAsync(Ct);
        return activity;
    }

    private static async Task<Room> AddRoomAsync(FastasysDbContext db, string name = "Mødelokale")
    {
        var room = new Room { Name = name };
        db.Rooms.Add(room);
        await db.SaveChangesAsync(Ct);
        return room;
    }

    [PostgresFact]
    public async Task CreateSchedule_StoresTimesInUtc_AndMeetingRoom()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var room = await AddRoomAsync(db);

        var result = await CreateController(db).CreateSchedule(activity.Id, new CreateScheduleDto(Start, End, room.Id));

        var created = Assert.IsType<CreatedAtActionResult>(result.Result);
        var dto = Assert.IsType<ScheduleDto>(created.Value);
        var stored = await db.Schedules.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(new DateTime(2027, 3, 24, 9, 0, 0, DateTimeKind.Utc), stored.StartTime);
        Assert.Equal(DateTimeKind.Utc, stored.StartTime.Kind);
        Assert.Equal(new DateTime(2027, 3, 24, 13, 0, 0, DateTimeKind.Utc), stored.EndTime);
        Assert.Equal(room.Id, stored.RoomId);
        Assert.Equal(stored.Id, dto.Id);
        Assert.Equal("Mødelokale", dto.RoomName);
        Assert.Empty(dto.Runs);
    }

    [PostgresFact]
    public async Task UpdateSchedule_PreservesTheOccurrenceAndItsTeamsAndAddsAndClearsBlocks()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var room = await AddRoomAsync(db);
        var schedule = new Schedule { Activity = activity, StartTime = Start.UtcDateTime, EndTime = End.UtcDateTime };
        var run = new Run { Schedule = schedule, Room = room, Number = 1 };
        db.Runs.Add(run);
        await db.SaveChangesAsync(Ct);
        var controller = CreateController(db);
        var block = new ScheduleBlockInput(End.AddHours(3), End.AddHours(5), room.Id);

        var result = await controller.UpdateSchedule(activity.Id, schedule.Id, new(Start, End, null, AdditionalBlocks: [block]));
        var saved = Assert.IsType<ScheduleDto>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Equal(schedule.Id, saved.Id);
        Assert.Equal(run.Id, Assert.Single(saved.Runs).Id);
        Assert.Equal(block.StartTime!.Value.UtcDateTime, Assert.Single(saved.AdditionalBlocks!).StartTime);
        Assert.Equal(room.Name, Assert.Single(saved.AdditionalBlocks!).RoomName);

        var legacy = await controller.UpdateSchedule(activity.Id, schedule.Id, new(Start, End, null));
        Assert.Single(Assert.IsType<ScheduleDto>(Assert.IsType<OkObjectResult>(legacy.Result).Value).AdditionalBlocks!);

        var conflict = await controller.UpdateSchedule(activity.Id, schedule.Id,
            new(Start, End, null, AdditionalBlocks: [block, block with { StartTime = End.AddHours(4) }]));
        Assert.IsType<BadRequestObjectResult>(conflict.Result);
        Assert.Single(db.ScheduleBlocks);

        var cleared = await controller.UpdateSchedule(activity.Id, schedule.Id, new(Start, End, null, AdditionalBlocks: []));
        Assert.Empty(Assert.IsType<ScheduleDto>(Assert.IsType<OkObjectResult>(cleared.Result).Value).AdditionalBlocks!);
        Assert.Empty(db.ScheduleBlocks);
        Assert.Equal(run.Id, (await db.Runs.SingleAsync(Ct)).Id);
    }

    [PostgresFact]
    public async Task BriefingUsesSeparateRoomAndSurvivesLegacyUpdateUntilExplicitlyCleared()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var meeting = await AddRoomAsync(db, "Fælles mødested");
        var briefing = await AddRoomAsync(db, "Briefingrum");
        var controller = CreateController(db);
        var briefingTime = Start.AddMinutes(-30);
        var created = await controller.CreateSchedule(
            activity.Id, new CreateScheduleDto(Start, End, meeting.Id, true, briefingTime, briefing.Id)
        );
        var schedule = Assert.IsType<ScheduleDto>(Assert.IsType<CreatedAtActionResult>(created.Result).Value);
        Assert.Equal(meeting.Id, schedule.RoomId);
        Assert.Equal(briefing.Id, schedule.BriefingRoomId);
        Assert.Equal(briefingTime.UtcDateTime, schedule.BriefingStartTime?.UtcDateTime);
        Assert.Equal("Briefingrum", schedule.BriefingRoomName);

        meeting.IsBookable = false;
        briefing.IsBookable = false;
        await db.SaveChangesAsync(Ct);

        var legacy = await controller.UpdateSchedule(activity.Id, schedule.Id, new UpdateScheduleDto(Start, End, meeting.Id));
        Assert.Equal(briefing.Id, Assert.IsType<ScheduleDto>(Assert.IsType<OkObjectResult>(legacy.Result).Value).BriefingRoomId);

        var cleared = await controller.UpdateSchedule(activity.Id, schedule.Id, new UpdateScheduleDto(Start, End, meeting.Id, false));
        var clearedDto = Assert.IsType<ScheduleDto>(Assert.IsType<OkObjectResult>(cleared.Result).Value);
        Assert.Null(clearedDto.BriefingRoomId);
        Assert.Null(clearedDto.BriefingStartTime);
        Assert.Equal(meeting.Id, clearedDto.RoomId);
    }

    [PostgresFact]
    public async Task CreateAndUpdateSchedule_RejectUnbookableMeetingAndBriefingRooms()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var bookable = await AddRoomAsync(db);
        var unavailable = await AddRoomAsync(db, "Ikke bookbar");
        unavailable.IsBookable = false;
        await db.SaveChangesAsync(Ct);
        var controller = CreateController(db);
        var briefingTime = Start.AddMinutes(-30);
        Assert.IsType<BadRequestObjectResult>((await controller.CreateSchedule(
            activity.Id, new CreateScheduleDto(Start, End, unavailable.Id)
        )).Result);
        Assert.IsType<BadRequestObjectResult>((await controller.CreateSchedule(
            activity.Id, new CreateScheduleDto(Start, End, bookable.Id, true, briefingTime, unavailable.Id)
        )).Result);
        var created = await controller.CreateSchedule(activity.Id, new CreateScheduleDto(Start, End, bookable.Id));
        var schedule = Assert.IsType<ScheduleDto>(Assert.IsType<CreatedAtActionResult>(created.Result).Value);
        Assert.IsType<BadRequestObjectResult>((await controller.UpdateSchedule(
            activity.Id, schedule.Id, new UpdateScheduleDto(Start, End, unavailable.Id)
        )).Result);
        Assert.IsType<BadRequestObjectResult>((await controller.UpdateSchedule(
            activity.Id, schedule.Id, new UpdateScheduleDto(Start, End, bookable.Id, true, briefingTime, unavailable.Id)
        )).Result);
        var stored = await db.Schedules.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(bookable.Id, stored.RoomId);
        Assert.Null(stored.BriefingRoomId);
    }

    [PostgresFact]
    public async Task RejectsMissingBriefingFieldsAndBriefingsAtOrAfterTheOccurrence()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var room = await AddRoomAsync(db);
        var controller = CreateController(db);
        var missing = await controller.CreateSchedule(activity.Id, new CreateScheduleDto(Start, End, room.Id, true));
        Assert.IsType<BadRequestObjectResult>(missing.Result);
        var late = await controller.CreateSchedule(activity.Id, new CreateScheduleDto(Start, End, room.Id, true, Start, room.Id));
        Assert.IsType<BadRequestObjectResult>(late.Result);
        Assert.Empty(await db.Schedules.ToListAsync(Ct));
    }

    [PostgresFact]
    public async Task CreateSchedule_AcrossTheSwitchToSummerTime_StoresTheRealInstants()
    {
        // Fastaval 2027: Saturday 27 March 23:00 (UTC+1) to Sunday 28 March 04:00 (UTC+2). The clocks go from 02:00
        // to 03:00 in between, so the schedule is four hours long, not five.
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var start = new DateTimeOffset(2027, 3, 27, 23, 0, 0, TimeSpan.FromHours(1));
        var end = new DateTimeOffset(2027, 3, 28, 4, 0, 0, TimeSpan.FromHours(2));

        var result = await CreateController(db).CreateSchedule(activity.Id, new CreateScheduleDto(start, end, null));

        Assert.IsType<CreatedAtActionResult>(result.Result);
        var stored = await db.Schedules.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(new DateTime(2027, 3, 27, 22, 0, 0, DateTimeKind.Utc), stored.StartTime);
        Assert.Equal(new DateTime(2027, 3, 28, 2, 0, 0, DateTimeKind.Utc), stored.EndTime);
        Assert.Equal(TimeSpan.FromHours(4), stored.EndTime - stored.StartTime);
    }

    [PostgresFact]
    public async Task CreateSchedule_SameInstantsWithOtherOffsets_IsADuplicate()
    {
        // 01:00 UTC on 28 March 2027 is 03:00 summer time; the check compares instants, not wall-clock times
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var controller = CreateController(db);
        await controller.CreateSchedule(activity.Id, new CreateScheduleDto(
            new DateTimeOffset(2027, 3, 28, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2027, 3, 28, 1, 0, 0, TimeSpan.Zero),
            null));

        var result = await controller.CreateSchedule(activity.Id, new CreateScheduleDto(
            new DateTimeOffset(2027, 3, 28, 1, 0, 0, TimeSpan.FromHours(1)),
            new DateTimeOffset(2027, 3, 28, 3, 0, 0, TimeSpan.FromHours(2)),
            null));

        Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Single(db.Schedules);
    }

    [PostgresFact]
    public async Task CreateSchedule_RefreshesActivityUpdatedAt()
    {
        // The previous system sets aktiviteter.updated when a schedule is created
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var old = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
        activity.UpdatedAt = old;
        await db.SaveChangesAsync(Ct);

        await CreateController(db).CreateSchedule(activity.Id, new CreateScheduleDto(Start, End, null));

        var stored = await db.Activities.AsNoTracking().SingleAsync(Ct);
        Assert.True(stored.UpdatedAt > old);
    }

    [PostgresTheory]
    [InlineData(null)]
    [InlineData(0)]
    public async Task CreateSchedule_NoRoomOrZero_MeansNoMeetingRoom(int? roomId)
    {
        // The previous system stores intval(lokale_id); 0 shows "Mødested: spørg venligst i informationen."
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);

        var result = await CreateController(db).CreateSchedule(activity.Id, new CreateScheduleDto(Start, End, roomId));

        Assert.IsType<CreatedAtActionResult>(result.Result);
        Assert.Null((await db.Schedules.AsNoTracking().SingleAsync(Ct)).RoomId);
    }

    [PostgresTheory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task CreateSchedule_StartMustBeBeforeEnd(int hoursAfterStart)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);

        var result = await CreateController(db).CreateSchedule(activity.Id, new CreateScheduleDto(Start, Start.AddHours(hoursAfterStart), null));

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Empty(db.Schedules);
    }

    [PostgresFact]
    public async Task CreateSchedule_RequiresStartAndEnd()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var controller = CreateController(db);

        Assert.IsType<BadRequestObjectResult>((await controller.CreateSchedule(activity.Id, new CreateScheduleDto(null, End, null))).Result);
        Assert.IsType<BadRequestObjectResult>((await controller.CreateSchedule(activity.Id, new CreateScheduleDto(Start, null, null))).Result);
        Assert.Empty(db.Schedules);
    }

    [PostgresFact]
    public async Task CreateSchedule_SameStartAndEndTwice_IsRefused()
    {
        // The previous system checks for an existing afvikling with the same aktivitet_id, start and slut
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var controller = CreateController(db);
        await controller.CreateSchedule(activity.Id, new CreateScheduleDto(Start, End, null));

        var result = await controller.CreateSchedule(activity.Id, new CreateScheduleDto(Start.ToUniversalTime(), End.ToUniversalTime(), null));

        Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Single(db.Schedules);
    }

    [PostgresFact]
    public async Task CreateSchedule_OverlappingButDifferentTimes_IsAllowed()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var controller = CreateController(db);
        await controller.CreateSchedule(activity.Id, new CreateScheduleDto(Start, End, null));

        var result = await controller.CreateSchedule(activity.Id, new CreateScheduleDto(Start.AddHours(1), End, null));

        Assert.IsType<CreatedAtActionResult>(result.Result);
        Assert.Equal(2, db.Schedules.Count());
    }

    [PostgresFact]
    public async Task CreateSchedule_SameTimesForAnotherActivity_IsAllowed()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var first = await AddActivityAsync(db, "Første");
        var second = await AddActivityAsync(db, "Anden");
        var controller = CreateController(db);
        await controller.CreateSchedule(first.Id, new CreateScheduleDto(Start, End, null));

        var result = await controller.CreateSchedule(second.Id, new CreateScheduleDto(Start, End, null));

        Assert.IsType<CreatedAtActionResult>(result.Result);
    }

    [PostgresFact]
    public async Task CreateSchedule_UnknownRoom_IsRefused()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);

        var result = await CreateController(db).CreateSchedule(activity.Id, new CreateScheduleDto(Start, End, 999));

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Empty(db.Schedules);
    }

    [PostgresFact]
    public async Task CreateSchedule_UnknownActivity_ReturnsNotFound()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);

        var result = await CreateController(db).CreateSchedule(999, new CreateScheduleDto(Start, End, null));

        Assert.IsType<NotFoundObjectResult>(result.Result);
    }

    [PostgresFact]
    public async Task GetSchedules_OrdersByStart_WithRunsByNumberAndTheirSeats()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var room = await AddRoomAsync(db, "Spillelokale");
        var late = new Schedule { ActivityId = activity.Id, StartTime = Start.UtcDateTime.AddDays(1), EndTime = End.UtcDateTime.AddDays(1) };
        var early = new Schedule { ActivityId = activity.Id, StartTime = Start.UtcDateTime, EndTime = End.UtcDateTime, RoomId = room.Id };
        db.Schedules.AddRange(late, early);
        await db.SaveChangesAsync(Ct);
        var second = new Run { ScheduleId = early.Id, Number = 2, RoomId = room.Id };
        var first = new Run { ScheduleId = early.Id, Number = 1, RoomId = room.Id };
        db.Runs.AddRange(second, first);
        var participant = new Participant { FirstName = "Test", LastName = "Spilleder" };
        db.Participants.Add(participant);
        await db.SaveChangesAsync(Ct);
        db.RunSeats.Add(new RunSeat { RunId = first.Id, SeatNumber = 1, ParticipantId = participant.Id, Role = RunSeatRole.GameMaster });
        await db.SaveChangesAsync(Ct);

        var result = await CreateController(db).GetSchedules(activity.Id);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var schedules = Assert.IsAssignableFrom<IEnumerable<ScheduleDto>>(ok.Value).ToList();
        Assert.Equal(new[] { early.Id, late.Id }, schedules.Select(s => s.Id));
        Assert.Equal("Spillelokale", schedules[0].RoomName);
        Assert.Null(schedules[1].RoomName);
        Assert.Equal(new[] { 1, 2 }, schedules[0].Runs.Select(r => r.Number));
        var seat = Assert.Single(schedules[0].Runs[0].Seats);
        Assert.Equal("Test Spilleder", seat.ParticipantName);
        Assert.False(schedules[0].Runs[0].NeedsGameMasters);
        Assert.True(schedules[0].Runs[1].NeedsGameMasters);
        Assert.Empty(schedules[1].Runs);
    }

    [PostgresFact]
    public async Task GetSchedules_UnknownActivity_ReturnsNotFound()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);

        var result = await CreateController(db).GetSchedules(999);

        Assert.IsType<NotFoundObjectResult>(result.Result);
    }

    // ---- aktivitet/editafvikling and aktivitet/sletafvikling ----

    // Thursday 25 March 2027, 12:00-15:00 in Copenhagen (still UTC+1)
    private static readonly DateTimeOffset NewStart = new(2027, 3, 25, 12, 0, 0, TimeSpan.FromHours(1));
    private static readonly DateTimeOffset NewEnd = NewStart.AddHours(3);

    private static async Task<Schedule> AddScheduleAsync(FastasysDbContext db, Activity activity, DateTimeOffset start, DateTimeOffset end, int? roomId = null)
    {
        var schedule = new Schedule { ActivityId = activity.Id, StartTime = start.UtcDateTime, EndTime = end.UtcDateTime, RoomId = roomId };
        db.Schedules.Add(schedule);
        await db.SaveChangesAsync(Ct);
        return schedule;
    }

    private static async Task<Run> AddRunAsync(FastasysDbContext db, Schedule schedule, Room room, int number = 1)
    {
        var run = new Run { ScheduleId = schedule.Id, Number = number, RoomId = room.Id };
        db.Runs.Add(run);
        await db.SaveChangesAsync(Ct);
        return run;
    }

    private static async Task<Schedule> ReloadAsync(FastasysDbContext db, int scheduleId) =>
        await db.Schedules.AsNoTracking().SingleAsync(s => s.Id == scheduleId, Ct);

    [PostgresFact]
    public async Task GetSchedule_ReturnsTheSchedule_WithItsRuns()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var room = await AddRoomAsync(db);
        var schedule = await AddScheduleAsync(db, activity, Start, End, room.Id);
        await AddRunAsync(db, schedule, room);

        var result = await CreateController(db).GetSchedule(activity.Id, schedule.Id);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var dto = Assert.IsType<ScheduleDto>(ok.Value);
        Assert.Equal(schedule.Id, dto.Id);
        Assert.Equal(activity.Id, dto.ActivityId);
        Assert.Equal(Start.UtcDateTime, dto.StartTime);
        Assert.Equal(End.UtcDateTime, dto.EndTime);
        Assert.Equal(room.Id, dto.RoomId);
        Assert.Equal("Mødelokale", dto.RoomName);
        Assert.Equal(1, Assert.Single(dto.Runs).Number);
    }

    [PostgresFact]
    public async Task GetSchedule_UnknownOrOfAnotherActivity_ReturnsNotFound()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var other = await AddActivityAsync(db, "Anden");
        var schedule = await AddScheduleAsync(db, activity, Start, End);
        var controller = CreateController(db);

        Assert.IsType<NotFoundObjectResult>((await controller.GetSchedule(activity.Id, 999)).Result);
        Assert.IsType<NotFoundObjectResult>((await controller.GetSchedule(other.Id, schedule.Id)).Result);
    }

    [PostgresFact]
    public async Task UpdateSchedule_ChangesTimesAndMeetingRoom_StoredInUtc()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var oldRoom = await AddRoomAsync(db, "Gammelt lokale");
        var newRoom = await AddRoomAsync(db, "Nyt lokale");
        var schedule = await AddScheduleAsync(db, activity, Start, End, oldRoom.Id);

        var result = await CreateController(db).UpdateSchedule(activity.Id, schedule.Id, new UpdateScheduleDto(NewStart, NewEnd, newRoom.Id));

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var dto = Assert.IsType<ScheduleDto>(ok.Value);
        var stored = await ReloadAsync(db, schedule.Id);
        Assert.Equal(new DateTime(2027, 3, 25, 11, 0, 0, DateTimeKind.Utc), stored.StartTime);
        Assert.Equal(new DateTime(2027, 3, 25, 14, 0, 0, DateTimeKind.Utc), stored.EndTime);
        Assert.Equal(newRoom.Id, stored.RoomId);
        Assert.Equal("Nyt lokale", dto.RoomName);
        Assert.Equal(stored.StartTime, dto.StartTime);
    }

    [PostgresFact]
    public async Task UpdateSchedule_RefreshesActivityUpdatedAt()
    {
        // The previous system sets aktiviteter.updated when a schedule is updated
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var schedule = await AddScheduleAsync(db, activity, Start, End);
        var old = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
        activity.UpdatedAt = old;
        await db.SaveChangesAsync(Ct);

        await CreateController(db).UpdateSchedule(activity.Id, schedule.Id, new UpdateScheduleDto(NewStart, NewEnd, null));

        var stored = await db.Activities.AsNoTracking().SingleAsync(Ct);
        Assert.True(stored.UpdatedAt > old);
    }

    [PostgresTheory]
    [InlineData(null)]
    [InlineData(0)]
    public async Task UpdateSchedule_NoRoomOrZero_RemovesTheMeetingRoom(int? roomId)
    {
        // The previous system stores intval(lokale_id)
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var room = await AddRoomAsync(db);
        var schedule = await AddScheduleAsync(db, activity, Start, End, room.Id);

        var result = await CreateController(db).UpdateSchedule(activity.Id, schedule.Id, new UpdateScheduleDto(Start, End, roomId));

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.Null((await ReloadAsync(db, schedule.Id)).RoomId);
    }

    [PostgresFact]
    public async Task UpdateSchedule_KeepingItsOwnTimes_IsAllowed()
    {
        // The previous system looks for another afvikling (id != this one) with the same aktivitet_id, start and slut
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var room = await AddRoomAsync(db);
        var schedule = await AddScheduleAsync(db, activity, Start, End);

        var result = await CreateController(db).UpdateSchedule(activity.Id, schedule.Id, new UpdateScheduleDto(Start, End, room.Id));

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal(room.Id, (await ReloadAsync(db, schedule.Id)).RoomId);
    }

    [PostgresFact]
    public async Task UpdateSchedule_ToTheTimesOfAnotherScheduleOfTheActivity_IsRefused()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        await AddScheduleAsync(db, activity, NewStart, NewEnd);
        var schedule = await AddScheduleAsync(db, activity, Start, End);

        var result = await CreateController(db).UpdateSchedule(activity.Id, schedule.Id, new UpdateScheduleDto(NewStart.ToUniversalTime(), NewEnd.ToUniversalTime(), null));

        Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Equal(Start.UtcDateTime, (await ReloadAsync(db, schedule.Id)).StartTime);
    }

    [PostgresFact]
    public async Task UpdateSchedule_ToTheTimesOfAnotherActivitysSchedule_IsAllowed()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var other = await AddActivityAsync(db, "Anden");
        await AddScheduleAsync(db, other, NewStart, NewEnd);
        var schedule = await AddScheduleAsync(db, activity, Start, End);

        var result = await CreateController(db).UpdateSchedule(activity.Id, schedule.Id, new UpdateScheduleDto(NewStart, NewEnd, null));

        Assert.IsType<OkObjectResult>(result.Result);
    }

    [PostgresTheory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task UpdateSchedule_StartMustBeBeforeEnd(int hoursAfterStart)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var schedule = await AddScheduleAsync(db, activity, Start, End);

        var result = await CreateController(db).UpdateSchedule(activity.Id, schedule.Id, new UpdateScheduleDto(NewStart, NewStart.AddHours(hoursAfterStart), null));

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal(Start.UtcDateTime, (await ReloadAsync(db, schedule.Id)).StartTime);
    }

    [PostgresFact]
    public async Task UpdateSchedule_RequiresStartAndEnd()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var schedule = await AddScheduleAsync(db, activity, Start, End);
        var controller = CreateController(db);

        Assert.IsType<BadRequestObjectResult>((await controller.UpdateSchedule(activity.Id, schedule.Id, new UpdateScheduleDto(null, NewEnd, null))).Result);
        Assert.IsType<BadRequestObjectResult>((await controller.UpdateSchedule(activity.Id, schedule.Id, new UpdateScheduleDto(NewStart, null, null))).Result);
        Assert.Equal(End.UtcDateTime, (await ReloadAsync(db, schedule.Id)).EndTime);
    }

    [PostgresFact]
    public async Task UpdateSchedule_UnknownRoom_IsRefused()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var room = await AddRoomAsync(db);
        var schedule = await AddScheduleAsync(db, activity, Start, End, room.Id);

        var result = await CreateController(db).UpdateSchedule(activity.Id, schedule.Id, new UpdateScheduleDto(NewStart, NewEnd, 999));

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal(room.Id, (await ReloadAsync(db, schedule.Id)).RoomId);
    }

    [PostgresFact]
    public async Task UpdateSchedule_UnknownOrOfAnotherActivity_ReturnsNotFound()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var other = await AddActivityAsync(db, "Anden");
        var schedule = await AddScheduleAsync(db, activity, Start, End);
        var controller = CreateController(db);

        Assert.IsType<NotFoundObjectResult>((await controller.UpdateSchedule(activity.Id, 999, new UpdateScheduleDto(NewStart, NewEnd, null))).Result);
        Assert.IsType<NotFoundObjectResult>((await controller.UpdateSchedule(other.Id, schedule.Id, new UpdateScheduleDto(NewStart, NewEnd, null))).Result);
        Assert.Equal(Start.UtcDateTime, (await ReloadAsync(db, schedule.Id)).StartTime);
    }

    [PostgresFact]
    public async Task UpdateSchedule_KeepsTheRunsAndTheirRooms()
    {
        // The previous system only updates the afvikling row; its hold keep their numbers and rooms
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var room = await AddRoomAsync(db);
        var schedule = await AddScheduleAsync(db, activity, Start, End, room.Id);
        var run = await AddRunAsync(db, schedule, room, number: 2);

        var result = await CreateController(db).UpdateSchedule(activity.Id, schedule.Id, new UpdateScheduleDto(NewStart, NewEnd, room.Id));

        var dto = Assert.IsType<ScheduleDto>(Assert.IsType<OkObjectResult>(result.Result).Value);
        var runDto = Assert.Single(dto.Runs);
        Assert.Equal(run.Id, runDto.Id);
        Assert.Equal(2, runDto.Number);
        Assert.Equal(room.Id, runDto.RoomId);
        Assert.Equal(NewStart.UtcDateTime, runDto.StartTime);
    }

    [PostgresFact]
    public async Task DeleteSchedule_WithoutRuns_DeletesIt()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var schedule = await AddScheduleAsync(db, activity, Start, End);
        var other = await AddScheduleAsync(db, activity, NewStart, NewEnd);

        var result = await CreateController(db).DeleteSchedule(activity.Id, schedule.Id);

        Assert.IsType<OkObjectResult>(result);
        Assert.Equal(other.Id, (await db.Schedules.AsNoTracking().SingleAsync(Ct)).Id);
    }

    [PostgresFact]
    public async Task DeleteSchedule_WithRuns_IsRefused_AndKeepsEverything()
    {
        // The previous system: the hold foreign key has no ON DELETE CASCADE, so the delete fails and nothing is removed
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var room = await AddRoomAsync(db);
        var schedule = await AddScheduleAsync(db, activity, Start, End);
        await AddRunAsync(db, schedule, room);

        var result = await CreateController(db).DeleteSchedule(activity.Id, schedule.Id);

        Assert.IsType<ConflictObjectResult>(result);
        Assert.Single(db.Schedules);
        Assert.Single(db.Runs);
    }

    [PostgresFact]
    public async Task DeleteSchedule_WithSignupWishes_IsRefused_AndSaysWhy()
    {
        // The previous system: deltagere_tilmeldinger's foreign key has no ON DELETE CASCADE either (agreed 2026-11-13)
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var schedule = await AddScheduleAsync(db, activity, Start, End);
        db.Participants.Add(new Participant { Id = 1, FirstName = "Testa", LastName = "Testesen" });
        db.ScheduleSignups.Add(new ScheduleSignup { ParticipantId = 1, ScheduleId = schedule.Id, Role = RunSeatRole.Player, Priority = 1 });
        await db.SaveChangesAsync(Ct);

        var result = Assert.IsType<ConflictObjectResult>(await CreateController(db).DeleteSchedule(activity.Id, schedule.Id));

        Assert.Equal("signups", result.Value?.GetType().GetProperty("reason")?.GetValue(result.Value));
        Assert.Single(db.Schedules);
        Assert.Single(db.ScheduleSignups);
    }

    [PostgresFact]
    public async Task DeleteSchedule_PreservesBallotsAndExistingConflictPrecedence()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var schedule = await AddScheduleAsync(db, activity, Start, End);
        var ballot = new ScenarioBallot { ScheduleId = schedule.Id, CodeHash = new string('A', 64), ExpiresAt = End.AddDays(1).ToUniversalTime() };
        var wish = new ScheduleSignup { Participant = new Participant { FirstName = "Synthetic" }, ScheduleId = schedule.Id, Role = RunSeatRole.Player, Priority = 1 };
        db.Add(wish);
        await db.SaveChangesAsync(Ct);
        await using var voting = new VotingDbContext(database.VotingOptions);
        voting.ScenarioBallots.Add(ballot);
        await voting.SaveChangesAsync(Ct);

        var controller = CreateController(db);
        var withWish = Assert.IsType<ConflictObjectResult>(await controller.DeleteSchedule(activity.Id, schedule.Id));
        Assert.Equal("signups", withWish.Value?.GetType().GetProperty("reason")?.GetValue(withWish.Value));
        db.ScheduleSignups.Remove(wish);
        await db.SaveChangesAsync(Ct);
        var withBallot = Assert.IsType<ConflictObjectResult>(await controller.DeleteSchedule(activity.Id, schedule.Id));
        Assert.Equal("ballots", withBallot.Value?.GetType().GetProperty("reason")?.GetValue(withBallot.Value));

        await using var verify = new FastasysDbContext(database.Options);
        Assert.True(await verify.Schedules.AnyAsync(row => row.Id == schedule.Id, Ct));
        Assert.Equal(ballot.CodeHash, (await voting.ScenarioBallots.AsNoTracking().SingleAsync(row => row.ScheduleId == schedule.Id, Ct)).CodeHash);
    }

    [PostgresFact]
    public async Task DeleteSchedule_DoesNotTouchActivityUpdatedAt()
    {
        // The previous system deleteAfvikling, unlike opretAfvikling and updateAfvikling, doesn't set aktiviteter.updated
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var schedule = await AddScheduleAsync(db, activity, Start, End);
        var old = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
        activity.UpdatedAt = old;
        await db.SaveChangesAsync(Ct);

        await CreateController(db).DeleteSchedule(activity.Id, schedule.Id);

        Assert.Equal(old, (await db.Activities.AsNoTracking().SingleAsync(Ct)).UpdatedAt);
    }

    [PostgresFact]
    public async Task DeleteSchedule_UnknownOrOfAnotherActivity_ReturnsNotFound()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = await AddActivityAsync(db);
        var other = await AddActivityAsync(db, "Anden");
        var schedule = await AddScheduleAsync(db, activity, Start, End);
        var controller = CreateController(db);

        Assert.IsType<NotFoundObjectResult>(await controller.DeleteSchedule(activity.Id, 999));
        Assert.IsType<NotFoundObjectResult>(await controller.DeleteSchedule(other.Id, schedule.Id));
        Assert.Single(db.Schedules);
    }
}
