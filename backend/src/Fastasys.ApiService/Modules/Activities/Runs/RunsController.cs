using Fastasys.ApiService.Modules.Activities.Programme;
using Fastasys.ApiService.ReadProjections.Activities;
using Fastasys.ApiService.Modules.Activities.Authorization;
using Fastasys.ApiService.Modules.Activities.Schedules;
using Fastasys.ApiService.Modules.Activities.Domain;
using Fastasys.ApiService.Modules.Activities.Karma;
using Fastasys.ApiService.Modules.Activities.Contracts;
using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Fastasys.ApiService.Modules.Rooms.Contracts;
using Fastasys.ApiService.Security;
using Fastasys.ApiService.Workflows.Programme;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Fastasys.ApiService.Modules.Activities.Runs;

public record RunSeatDto(int SeatNumber, int ParticipantId, string ParticipantName, int? Karma, RunSeatRole Role);

public record RunDto(
    int Id,
    int Number,
    int ScheduleId,
    int ActivityId,
    string ActivityTitle,
    DateTime StartTime,
    DateTime EndTime,
    int RoomId,
    string RoomName,
    bool NeedsPlayers,
    bool NeedsGameMasters,
    bool CanUsePlayers,
    IReadOnlyList<RunSeatDto> Seats,
    bool IsCancelled,
    ActivityType? ActivityType = null
);

public record RunSummaryDto(
    int Id,
    int Number,
    int ActivityId,
    string ActivityTitle,
    // Not in the previous system hold/visalle. The runs list filters on it.
    ActivityType ActivityType,
    DateTime StartTime,
    DateTime EndTime,
    int RoomId,
    string RoomName,
    bool NeedsPlayers,
    bool NeedsGameMasters,
    bool IsCancelled,
    int PlayerCount = 0,
    int GameMasterCount = 0
);

public record RunRoomDto(int Id, string Name, string Location);

public record CreateRunDto(int ScheduleId, int RoomId);

public record UpdateRunDto(int RoomId);

public record CreateRunSeatDto(
    int ParticipantId,
    RunSeatRole Role,
    bool RequireEligibleSignup = false,
    RunSeatRole? SignupRole = null
);

// The previous system: hold (GroupsController, GroupsModel, entities Hold and Pladser)
[ApiController]
[Route("api/[controller]")]
[Authorize]
[AuditChanges]
public class RunsController(FastasysDbContext db, ILogger<RunsController> logger, KarmaService karma, IRoomBookingFacts roomFacts, ProgrammeConflicts programmeConflicts, IActivityRunWrites writes) : ControllerBase
{
    private ActivityAccess? Access => ActivityAccess.Current(ControllerContext.HttpContext);

    // The previous system hold/visalle: every run, in id order
    [HttpGet]
    [ActivityAccess(ActivityAccessMode.View)]
    public async Task<ActionResult<IEnumerable<RunSummaryDto>>> GetAll()
    {
        var query = db.Runs.AsNoTracking();
        if (Access is { } access) query = query.Where(r => access.ViewTypes.Contains(r.Schedule.Activity.Type));
        var rows = await query
            .OrderBy(r => r.Id)
            .Select(r => new
            {
                r.Id,
                r.Number,
                r.Schedule.ActivityId,
                ActivityTitle = r.Schedule.Activity.Title,
                ActivityType = r.Schedule.Activity.Type,
                r.Schedule.StartTime,
                r.Schedule.EndTime,
                IsCancelled = r.Schedule.CancelledAt != null,
                r.RoomId,
                RoomName = r.Room.Name,
                r.Schedule.Activity.MinPlayersPerTeam,
                r.Schedule.Activity.GameMastersPerTeam,
                Players = r.Seats.Count(s => s.Role == RunSeatRole.Player),
                GameMasters = r.Seats.Count(s => s.Role == RunSeatRole.GameMaster),
            })
            .ToListAsync();

        var runs = rows.Select(r => new RunSummaryDto(
            r.Id,
            r.Number,
            r.ActivityId,
            r.ActivityTitle,
            r.ActivityType,
            r.StartTime,
            r.EndTime,
            r.RoomId,
            r.RoomName,
            !r.IsCancelled && RunRules.NeedsPlayers(r.Players, r.MinPlayersPerTeam),
            !r.IsCancelled && RunRules.NeedsGameMasters(r.GameMasters, r.GameMastersPerTeam),
            r.IsCancelled,
            r.Players,
            r.GameMasters
        ));

        return Ok(runs);
    }

    // The previous system hold/vis/:id:
    [HttpGet("{id:int}")]
    [ActivityAccess(ActivityAccessMode.View, ActivityResource.Run)]
    public async Task<ActionResult<RunDto>> Get(int id)
    {
        var run = await LoadRunAsync(id);
        if (run == null)
            return NotFound(new { message = "Run not found" });
        return Ok(await ToDtoAsync(run));
    }

    [HttpGet("schedule/{scheduleId:int}/available-rooms")]
    [ActivityAccess(ActivityAccessMode.Teams, ActivityResource.Schedule)]
    public async Task<ActionResult<IEnumerable<RunRoomDto>>> GetAvailableRoomsForSchedule(int scheduleId)
    {
        var schedule = await db.Schedules.AsNoTracking().Include(s => s.Activity).Include(s => s.AdditionalBlocks)
            .SingleOrDefaultAsync(s => s.Id == scheduleId);
        if (schedule == null)
            return NotFound(new { message = "Could not find schedule" });
        if (schedule.CancelledAt != null)
            return Conflict(new { message = "Schedule is cancelled" });

        if (!await CanUseFixedBlockRoomsAsync(schedule))
            return Ok(Array.Empty<RunRoomDto>());

        var bookings = await ScheduleTiming.LoadRoomBookingsAsync(db);
        var rooms = (await roomFacts.ReadBookableRoomsAsync()).Select(r => new RunRoomDto(r.Id, r.Name, r.Location)).ToList();
        return Ok(rooms.Where(room => IsTeamRoomFree(schedule, room.Id, bookings)).ToList());
    }

    private static bool IsTeamRoomFree(Schedule schedule, int roomId, IReadOnlyList<RoomBooking> bookings) =>
        ScheduleTiming.AreRoomsFree(ScheduleTiming.Bookings(roomId, schedule.StartTime, schedule.EndTime,
            schedule.Activity.IsRoomExclusive, schedule.AdditionalBlocks.Where(block => !block.RoomId.HasValue)), bookings);

    private async Task<bool> CanUseFixedBlockRoomsAsync(Schedule schedule)
    {
        var overrides = schedule.AdditionalBlocks.Where(block => block.RoomId.HasValue)
            .Select(block => new RoomBooking(block.RoomId!.Value, block.StartTime, block.EndTime, schedule.Activity.IsRoomExclusive))
            .ToArray();
        // These are shared by all teams in this occurrence, so only another occurrence can block them.
        return overrides.Length == 0 || ScheduleTiming.AreRoomsFree(overrides,
            await ScheduleTiming.LoadRoomBookingsAsync(db, excludingScheduleId: schedule.Id));
    }

    // Allocate the next team number and recheck the selected room under the booking lock.
    [HttpPost]
    [ActivityAccess(ActivityAccessMode.Teams, ActivityResource.CreateRun)]
    public async Task<ActionResult<RunDto>> Create([FromBody] CreateRunDto dto)
    {
        await using var transaction = await ScheduleWriteLock.AcquireAsync(db, dto.ScheduleId);
        var schedule = await db.Schedules.AsNoTracking().Include(s => s.Activity).Include(s => s.AdditionalBlocks).FirstOrDefaultAsync(s => s.Id == dto.ScheduleId);
        if (schedule == null)
            return NotFound(new { message = "Could not find schedule" });
        if (schedule.CancelledAt != null)
            return Conflict(new { message = "Schedule is cancelled" });

        await ScheduleWriteLock.AcquireRoomsAsync(db);
        var isBookable = await roomFacts.ReadBookabilityAsync(dto.RoomId);
        if (isBookable is null)
            return BadRequest(new { message = "Choose a valid room" });
        if (!isBookable.Value || !await CanUseFixedBlockRoomsAsync(schedule)
            || !IsTeamRoomFree(schedule, dto.RoomId, await ScheduleTiming.LoadRoomBookingsAsync(db)))
            return Conflict(new { code = "run_room_unavailable", message = "Room is no longer available" });

        int runId;
        try
        {
            runId = await writes.CreateAsync(schedule.Id, dto.RoomId, transaction?.GetDbTransaction());
        }
        catch (DbUpdateException)
        {
            // Another run got the same number at the same time (unique schedule + number)
            return Conflict(new { message = "Failed to create group" });
        }

        logger.LogInformation("Run {RunId} created by user {UserId}", runId, CurrentUserId());
        if (transaction != null)
            await transaction.CommitAsync();

        var created = await LoadRunAsync(runId);
        return CreatedAtAction(nameof(Get), new { id = runId }, await ToDtoAsync(created!));
    }

    // The previous system hold/edit/:id: offers the run's current room first, then every room free during the schedule
    [HttpGet("{id:int}/available-rooms")]
    [ActivityAccess(ActivityAccessMode.Manage, ActivityResource.Run)]
    public async Task<ActionResult<IEnumerable<RunRoomDto>>> GetAvailableRooms(int id)
    {
        var run = await db
            .Runs.AsNoTracking()
            .Include(r => r.Room)
            .Include(r => r.Schedule)
                .ThenInclude(s => s.Activity)
            .Include(r => r.Schedule).ThenInclude(schedule => schedule.AdditionalBlocks)
            .FirstOrDefaultAsync(r => r.Id == id);
        if (run == null)
            return NotFound(new { message = "Run not found" });

        var bookings = await ScheduleTiming.LoadRoomBookingsAsync(db, excludingRunId: id);
        var rooms = (await roomFacts.ReadBookableRoomsAsync()).Where(r => r.Id != run.RoomId).OrderBy(r => r.Id).ToList();

        // Shared continuation rooms do not move when editing the team's regular room.
        var available = rooms.Where(room => CanUseRoom(run, room.Id, bookings))
            .Select(room => new RunRoomDto(room.Id, room.Name, room.Location));

        return Ok((run.Room.IsBookable
            ? available.Prepend(new RunRoomDto(run.Room.Id, run.Room.Name, run.Room.Location))
            : available).ToList());
    }

    // The previous system hold/edit/:id: only the room can be changed
    [HttpPut("{id:int}")]
    [ActivityAccess(ActivityAccessMode.Manage, ActivityResource.Run)]
    public async Task<ActionResult<RunDto>> Update(int id, [FromBody] UpdateRunDto dto)
    {
        var scheduleId = await db.Runs.Where(r => r.Id == id).Select(r => (int?)r.ScheduleId).SingleOrDefaultAsync();
        if (scheduleId == null)
            return NotFound(new { message = "Run not found" });

        await using var transaction = await ScheduleWriteLock.AcquireAsync(db, scheduleId.Value);
        await ScheduleWriteLock.AcquireRoomsAsync(db);
        var run = await db
            .Runs.AsNoTracking().Include(r => r.Schedule)
                .ThenInclude(s => s.Activity)
            .Include(r => r.Schedule).ThenInclude(schedule => schedule.AdditionalBlocks)
            .FirstOrDefaultAsync(r => r.Id == id);
        if (run == null)
            return NotFound(new { message = "Run not found" });

        var (isValid, error) = await ValidateRoomAsync(run, dto.RoomId);
        if (!isValid)
            return BadRequest(new { message = error });

        await writes.UpdateRoomAsync(id, dto.RoomId, transaction?.GetDbTransaction());

        logger.LogInformation("Run {RunId} updated by user {UserId}", run.Id, CurrentUserId());
        if (transaction != null)
            await transaction.CommitAsync();

        var updated = await LoadRunAsync(id);
        return Ok(await ToDtoAsync(updated!));
    }

    // The previous system hold/slet/:id: and hold/ajaxdeletegroup/:id:. A run with participants can only be deleted when
    // their seats are removed too (the previous system "override"); otherwise the foreign key makes the delete fail.
    [HttpDelete("{id:int}")]
    [ActivityAccess(ActivityAccessMode.Teams, ActivityResource.Run)]
    public async Task<IActionResult> Delete(int id, [FromQuery] bool removeParticipants = false)
    {
        var run = await db.Runs.AsNoTracking().Include(r => r.Seats).FirstOrDefaultAsync(r => r.Id == id);
        if (run == null)
            return NotFound(new { message = "Run not found" });

        if (run.Seats.Count > 0 && !removeParticipants)
            return Conflict(new { message = "Run has participants and cannot be deleted" });

        await writes.DeleteRunAsync(id, removeParticipants);

        logger.LogInformation("Run {RunId} deleted by user {UserId}", id, CurrentUserId());

        return Ok(new { message = "Run deleted successfully" });
    }

    // The previous system groups/scheduleparticipant with to_group
    [HttpPost("{id:int}/seats")]
    [ActivityAccess(ActivityAccessMode.Teams, ActivityResource.Run)]
    public async Task<ActionResult<RunDto>> CreateSeat(int id, [FromBody] CreateRunSeatDto dto)
    {
        if (!Enum.IsDefined(dto.Role) || (dto.SignupRole is { } signupRole && !Enum.IsDefined(signupRole)))
            return BadRequest(new { message = "Unknown role" });

        var scheduleId = await db.Runs.Where(r => r.Id == id).Select(r => (int?)r.ScheduleId).SingleOrDefaultAsync();
        if (scheduleId == null)
            return NotFound(new { message = "Run not found" });

        await using var transaction = await ScheduleWriteLock.AcquireAsync(db, scheduleId.Value, lockProgramme: true);
        var run = await db
            .Runs.AsNoTracking().Include(r => r.Schedule)
                .ThenInclude(s => s.Activity)
            .Include(r => r.Schedule).ThenInclude(schedule => schedule.AdditionalBlocks)
            .Include(r => r.Seats)
            .FirstOrDefaultAsync(r => r.Id == id);
        if (run == null)
            return NotFound(new { message = "Run not found" });

        // Picker transactions for different schedules can affect the same participant.
        // Lock that row after the occurrence lock to serialize concurrent picker assignments.
        var groupId = await db.JuniorSignupGroupMembers.AsNoTracking().Where(row => row.ScheduleId == run.ScheduleId)
            .Select(row => (int?)row.GroupId).SingleOrDefaultAsync();
        if (db.Database.IsNpgsql())
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM participants WHERE \"Id\" = {dto.ParticipantId} FOR UPDATE"
            );

        var participant = await ActivityParticipantFacts.From(db.Participants.AsNoTracking().Where(p => p.Id == dto.ParticipantId)).SingleOrDefaultAsync();
        if (participant == null)
            return NotFound(new { message = "Participant not found" });

        if (run.Schedule.CancelledAt != null)
            return Conflict(new { message = "Schedule is cancelled" });

        if (
            (dto.RequireEligibleSignup || groupId.HasValue)
            && !await CanAssignSignupAsync(run.Schedule, participant, dto.SignupRole ?? dto.Role, dto.Role, groupId)
        )
            return Conflict(
                new { code = "signup_not_eligible", message = "This signup is no longer eligible for assignment" }
            );

        if (JuniorAssignmentRules.RequiresTime(run.Schedule.Activity))
        {
            var spots = await ParticipantSpots.LoadAsync(db, participant.SpotIdentity);
            var activeGroupScheduleIds = await db.JuniorSignupGroupMembers.AsNoTracking()
                .Where(member => member.Schedule.Runs.Any(team => team.Seats.Any(seat => seat.ParticipantId == dto.ParticipantId)))
                .Select(member => member.ScheduleId).ToArrayAsync();
            var conflicting = spots.Where(spot => !spot.IsCancelled && (groupId.HasValue
                ? JuniorAssignmentRules.RequiresTime(spot.Type, spot.IsTimeExclusive)
                : spot.ScheduleId is int schedule && activeGroupScheduleIds.Contains(schedule)));
            if (JuniorAssignmentRules.Overlaps(run.Schedule, conflicting))
                return Conflict(new { code = "junior_group_time_overlap" });
        }
        if (groupId.HasValue || run.Schedule.Activity.IsTimeExclusive || run.Schedule.Activity.Type is ActivityType.Scenario or ActivityType.BoardGame)
        {
            var windows = ScheduleTiming.Windows(run.Schedule).Select(window => new ProgrammeWindow(window.Item1, window.Item2)).ToArray();
            var blockers = await programmeConflicts.FindHeroBlockersAsync([dto.ParticipantId], windows);
            if (blockers.Count > 0)
                return Conflict(new { code = "hero_shift_overlap", blockers });
        }

        var (isValid, error) = ValidateSeat(run, dto);
        if (!isValid)
            return Conflict(new { message = error });

        try
        {
            await writes.ApplySeatsAsync([], [], [new RunSeatDraft(run.Id, RunRules.NextSeatNumber(run.Seats.Select(s => s.SeatNumber)), dto.ParticipantId, dto.Role)], transaction?.GetDbTransaction());
        }
        catch (DbUpdateException)
        {
            // Another seat was taken at the same time (primary key run + seat number, unique run + participant)
            return Conflict(new { message = "Could not add to group" });
        }

        logger.LogInformation(
            "Participant {ParticipantId} added to run {RunId} by user {UserId}",
            dto.ParticipantId,
            run.Id,
            CurrentUserId()
        );
        if (transaction != null)
            await transaction.CommitAsync();

        var updated = await LoadRunAsync(id);
        return Ok(await ToDtoAsync(updated!));
    }

    [HttpPut("{id:int}/seats/{participantId:int}/game-master")]
    [ActivityAccess(ActivityAccessMode.Teams, ActivityResource.Run)]
    public async Task<ActionResult<RunDto>> PromoteToGameMaster(int id, int participantId, [FromQuery] int? replaceGameMasterId = null)
    {
        var scheduleId = await db.Runs.Where(r => r.Id == id).Select(r => (int?)r.ScheduleId).SingleOrDefaultAsync();
        if (scheduleId == null)
            return NotFound(new { message = "Run not found" });

        await using var transaction = await ScheduleWriteLock.AcquireAsync(db, scheduleId.Value);
        var run = await db
            .Runs.AsNoTracking().Include(r => r.Schedule)
                .ThenInclude(s => s.Activity)
            .Include(r => r.Seats)
            .FirstOrDefaultAsync(r => r.Id == id);
        if (run == null)
            return NotFound(new { message = "Run not found" });

        if (run.Schedule.CancelledAt != null)
            return Conflict(new { message = "Schedule is cancelled" });

        var seat = run.Seats.SingleOrDefault(s => s.ParticipantId == participantId);
        if (seat == null)
            return NotFound(new { message = "Participant is not on the run" });

        var gameMasterCapacity = run.Schedule.Activity.GameMastersPerTeam;
        var hasOpenGameMasterSeat = RunRules.NeedsGameMasters(
            run.Seats.Count(s => s.Role == RunSeatRole.GameMaster),
            gameMasterCapacity
        );

        var changes = new List<RunSeatRoleChange>();
        if (replaceGameMasterId is { } incumbentId)
        {
            var incumbent = run.Seats.SingleOrDefault(s => s.ParticipantId == incumbentId);
            if (gameMasterCapacity <= 0 || hasOpenGameMasterSeat || seat.Role != RunSeatRole.Player
                || incumbent?.Role != RunSeatRole.GameMaster)
                return Conflict(new { message = "The selected game master or team has changed" });

            changes.Add(new(run.Id, incumbent.SeatNumber, incumbent.ParticipantId, RunSeatRole.Player));
            changes.Add(new(run.Id, seat.SeatNumber, seat.ParticipantId, RunSeatRole.GameMaster));
        }
        else if (seat.Role == RunSeatRole.Player)
        {
            if (!hasOpenGameMasterSeat)
                return Conflict(new { message = "The run needs no more game masters" });

            changes.Add(new(run.Id, seat.SeatNumber, seat.ParticipantId, RunSeatRole.GameMaster));
        }

        try
        {
            await writes.ApplySeatsAsync([], changes, [], transaction?.GetDbTransaction());
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new { message = "A participant's seat changed" });
        }

        if (transaction != null)
            await transaction.CommitAsync();

        var updated = await LoadRunAsync(id);
        return Ok(await ToDtoAsync(updated!));
    }

    // The previous system groups/scheduleparticipant with from_group. Like the previous system, removing a participant who is not on
    // the run is not an error.
    [HttpDelete("{id:int}/seats/{participantId:int}")]
    [ActivityAccess(ActivityAccessMode.Teams, ActivityResource.Run)]
    public async Task<ActionResult<RunDto>> DeleteSeat(int id, int participantId)
    {
        if (!await db.Runs.AnyAsync(r => r.Id == id))
            return NotFound(new { message = "Run not found" });

        if (!await db.Participants.AnyAsync(p => p.Id == participantId))
        {
            return NotFound(new { message = "Participant not found" });
        }

        if (await writes.RemoveSeatAsync(id, participantId))
        {
            logger.LogInformation(
                "Participant {ParticipantId} removed from run {RunId} by user {UserId}",
                participantId,
                id,
                CurrentUserId()
            );
        }

        var updated = await LoadRunAsync(id);
        return Ok(await ToDtoAsync(updated!));
    }

    // Maps a run with its room and seats (with participants) loaded. The schedule is passed separately and must
    // have its activity loaded.
    internal static RunDto ToDto(Run run, Schedule schedule, IReadOnlyDictionary<int, int>? karma, bool mayReadRoster = true)
    {
        var activity = schedule.Activity;
        var players = run.Seats.Count(s => s.Role == RunSeatRole.Player);
        var gameMasters = run.Seats.Count(s => s.Role == RunSeatRole.GameMaster);
        var isCancelled = schedule.CancelledAt != null;

        // The previous system Hold::getPladser orders by pladsnummer. The previous system shows "fornavn efternavn"; Fastasys shows the
        // chosen name (agreed 2026-11-21).
        var seats = (mayReadRoster ? run.Seats.AsEnumerable() : Enumerable.Empty<RunSeat>())
            .OrderBy(s => s.SeatNumber)
            .Select(s => new RunSeatDto(
                s.SeatNumber,
                s.ParticipantId,
                s.Participant.DisplayName(),
                karma?.GetValueOrDefault(s.ParticipantId),
                s.Role
            ))
            .ToList();

        return new RunDto(
            run.Id,
            run.Number,
            schedule.Id,
            activity.Id,
            activity.Title,
            schedule.StartTime,
            schedule.EndTime,
            run.RoomId,
            run.Room.Name,
            !isCancelled && RunRules.NeedsPlayers(players, activity.MinPlayersPerTeam),
            !isCancelled && RunRules.NeedsGameMasters(gameMasters, activity.GameMastersPerTeam),
            !isCancelled && RunRules.CanUsePlayers(players, activity.MaxPlayersPerTeam),
            seats,
            isCancelled,
            activity.Type
        );
    }

    private async Task<bool> CanAssignSignupAsync(
        Schedule schedule,
        ActivityParticipantFacts participant,
        RunSeatRole signupRole,
        RunSeatRole role,
        int? groupId = null
    )
    {
        if (
            participant.IsAnnulled
            || participant.IsActivityLocked
            || !SignupRules.CanWish(signupRole, schedule.Activity.GameMastersPerTeam)
            || !SignupRules.CanWish(role, schedule.Activity.GameMastersPerTeam)
            || !(groupId is { } group
                ? await db.JuniorSignupGroupWishes.AnyAsync(wish => wish.ParticipantId == participant.Id && wish.GroupId == group && wish.Role == signupRole)
                : await db.ScheduleSignups.AnyAsync(wish => wish.ParticipantId == participant.Id && wish.ScheduleId == schedule.Id && wish.Role == signupRole))
        )
            return false;

        var seats = db
            .RunSeats.AsNoTracking()
            .Where(seat => seat.ParticipantId == participant.Id && seat.Run.Schedule.CancelledAt == null);
        if (groupId is { } groupKey && (await db.JuniorSignupGroupMembers.AnyAsync(member =>
                member.GroupId == groupKey && member.ScheduleId != schedule.Id && seats.Any(seat => seat.Run.ScheduleId == member.ScheduleId))
            || await db.Schedules.AnyAsync(row => row.Id == schedule.Id && row.Visibility != null && !row.Visibility.ShowInSignup)))
            return false;
        if (await seats.AnyAsync(seat => seat.Run.ScheduleId == schedule.Id))
            return false;

        if (
            role == RunSeatRole.Player
            && !schedule.Activity.IsReplayable
            && await seats.AnyAsync(seat =>
                seat.Role == RunSeatRole.Player && seat.Run.Schedule.ActivityId == schedule.ActivityId
            )
        )
            return false;

        if (!schedule.Activity.IsTimeExclusive)
            return true;

        var spots = await ParticipantSpots.LoadAsync(db, participant.SpotIdentity);
        var busy = ParticipantSpots.BusyPeriods(spots.Where(spot => !spot.IsCancelled)).ToList();
        return ScheduleTiming.Windows(schedule).All(window => !RunRules.IsBusyBetween(busy, window.Start, window.End));
    }

    // Returns whether the participant can get a seat on the run and, if not, why
    private static (bool IsValid, string Error) ValidateSeat(Run run, CreateRunSeatDto dto)
    {
        if (run.Seats.Any(s => s.ParticipantId == dto.ParticipantId))
        {
            return (false, "Participant is already on the run");
        }

        var players = run.Seats.Count(s => s.Role == RunSeatRole.Player);
        var gameMasters = run.Seats.Count(s => s.Role == RunSeatRole.GameMaster);
        if (!RunRules.HasRoomFor(dto.Role, players, gameMasters, run.Schedule.Activity.MaxPlayersPerTeam, run.Schedule.Activity.GameMastersPerTeam))
        {
            return (
                false,
                dto.Role == RunSeatRole.Player
                    ? "The run cannot use more players"
                    : "The run needs no more game masters"
            );
        }

        return (true, string.Empty);
    }

    // The previous system only offers the current room and the free rooms in the edit form; the server didn't check.
    // Returns whether the room can be used and, if not, why.
    private async Task<(bool IsValid, string Error)> ValidateRoomAsync(Run run, int roomId)
    {
        if (roomId == run.RoomId)
            return (true, string.Empty);

        var isBookable = await roomFacts.ReadBookabilityAsync(roomId);
        if (isBookable is null)
            return (false, "Unknown room");
        if (isBookable == false)
            return (false, "Room is not bookable");

        var bookings = await ScheduleTiming.LoadRoomBookingsAsync(db, excludingRunId: run.Id);
        if (!CanUseRoom(run, roomId, bookings))
            return (false, "Room is not available at that time");

        return (true, string.Empty);
    }

    private static bool CanUseRoom(Run run, int room, IReadOnlyCollection<RoomBooking> bookings) =>
        ScheduleTiming.AreRoomsFree(ScheduleTiming.Bookings(room, run.Schedule.StartTime, run.Schedule.EndTime,
            run.Schedule.Activity.IsRoomExclusive, run.Schedule.AdditionalBlocks.Where(block => !block.RoomId.HasValue)), bookings);

    private async Task<RunDto> ToDtoAsync(Run run) =>
        ToDto(run, run.Schedule, (Access?.Teams ?? TeamPlacementAccess.CanManage(ControllerContext.HttpContext?.User))
            ? await karma.CalculateAsync(run.Seats.Select(s => s.ParticipantId))
            : null, Access?.Roster ?? true);

    private async Task<Run?> LoadRunAsync(int id) =>
        await db
            .Runs.AsNoTracking()
            .Include(r => r.Schedule)
                .ThenInclude(s => s.Activity)
            .Include(r => r.Schedule).ThenInclude(schedule => schedule.AdditionalBlocks)
            .Include(r => r.Room)
            .Include(r => r.Seats)
                .ThenInclude(s => s.Participant)
            .AsSplitQuery()
            .FirstOrDefaultAsync(r => r.Id == id);

    private string? CurrentUserId() => User?.FindFirstValue(ClaimTypes.NameIdentifier);
}
