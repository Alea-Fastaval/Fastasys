using Fastasys.ApiService.Workflows.Programme;
using Fastasys.ApiService.Security;
using Fastasys.ApiService.Modules.Activities.Programme;
using Fastasys.ApiService.Modules.Activities.Runs;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Activities.Domain;
using Fastasys.ApiService.Modules.Activities.Schedules;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Fastasys.ApiService.Modules.Activities.Catalog;

// The previous system: afvikling. The room is the meeting room; each run has its own room.
public record ScheduleDto(
    int Id,
    int ActivityId,
    DateTime StartTime,
    DateTime EndTime,
    int? RoomId,
    string? RoomName,
    IReadOnlyList<RunDto> Runs,
    bool IsCancelled,
    DateTimeOffset? CancelledAt,
    DateTimeOffset? BriefingStartTime,
    int? BriefingRoomId,
    string? BriefingRoomName,
    IReadOnlyList<ScheduleBlockDto>? AdditionalBlocks = null,
    bool ShowInSignup = true,
    bool ShowInProgramme = true,
    bool SignupOnly = false
);

public sealed record ScheduleBlockDto(DateTime StartTime, DateTime EndTime, int? RoomId, string? RoomName);

public sealed record ScheduleBlockInput(DateTimeOffset? StartTime, DateTimeOffset? EndTime, int? RoomId);

// The previous system aktivitet/opretafvikling: start, slut and mødelokale. Times are instants; they are stored in UTC.
public record CreateScheduleDto(
    DateTimeOffset? StartTime,
    DateTimeOffset? EndTime,
    int? RoomId,
    bool? BriefingEnabled = null,
    DateTimeOffset? BriefingStartTime = null,
    int? BriefingRoomId = null,
    bool? ShowInSignup = null,
    bool? ShowInProgramme = null,
    bool? SignupOnly = null
);

// The previous system aktivitet/editafvikling: the same fields as creating
public record UpdateScheduleDto(
    DateTimeOffset? StartTime,
    DateTimeOffset? EndTime,
    int? RoomId,
    bool? BriefingEnabled = null,
    DateTimeOffset? BriefingStartTime = null,
    int? BriefingRoomId = null,
    IReadOnlyList<ScheduleBlockInput?>? AdditionalBlocks = null,
    bool? ShowInSignup = null,
    bool? ShowInProgramme = null,
    bool? SignupOnly = null
);

public record UpdateScheduleCancellationDto(bool? IsCancelled);

public partial class ActivitiesController
{
    private const string ScheduleHasRunsMessage = "Schedule has runs and cannot be deleted";

    // The previous system aktivitet/vis/:id: lists the activity's schedules by start time, each with its runs and their seats
    [HttpGet("{id:int}/schedules")]
    [ActivityAccess(ActivityAccessMode.View, ActivityResource.Activity)]
    public async Task<ActionResult<IEnumerable<ScheduleDto>>> GetSchedules(int id)
    {
        if (!await db.Activities.AnyAsync(a => a.Id == id))
            return NotFound(new { message = "Activity not found" });

        var schedules = await SchedulesWithRuns()
            .Where(s => s.ActivityId == id)
            .OrderBy(s => s.StartTime)
            .ThenBy(s => s.Id)
            .ToListAsync();

        var karma = MayManageTeams
            ? await _karma.CalculateAsync(schedules.SelectMany(s => s.Runs).SelectMany(r => r.Seats).Select(s => s.ParticipantId))
            : null;
        return Ok(schedules.Select(s => ToDto(s, karma, MayReadRoster)).ToList());
    }

    // The previous system aktivitet/editafvikling/:id: shows the schedule in the edit form
    [HttpGet("{id:int}/schedules/{scheduleId:int}")]
    [ActivityAccess(ActivityAccessMode.View, ActivityResource.Activity)]
    public async Task<ActionResult<ScheduleDto>> GetSchedule(int id, int scheduleId)
    {
        var schedule = await SchedulesWithRuns().FirstOrDefaultAsync(s => s.Id == scheduleId && s.ActivityId == id);
        if (schedule == null)
            return NotFound(new { message = "Schedule not found" });
        return Ok(await ToDtoAsync(schedule));
    }

    [HttpPut("{id:int}/schedules/{scheduleId:int}/cancellation")]
    [ActivityAccess(ActivityAccessMode.Manage, ActivityResource.Activity)]
    public async Task<ActionResult<ScheduleDto>> SetCancellation(
        int id,
        int scheduleId,
        [FromBody] UpdateScheduleCancellationDto dto
    )
    {
        if (dto.IsCancelled == null)
            return BadRequest(new { message = "IsCancelled is required" });
        await using var transaction = await ScheduleWriteLock.AcquireAsync(db, scheduleId, lockProgramme: true);
        var schedule = await db
            .Schedules.AsNoTracking().Include(s => s.Activity).Include(s => s.AdditionalBlocks)
            .SingleOrDefaultAsync(s => s.Id == scheduleId && s.ActivityId == id);
        if (schedule == null)
            return NotFound(new { message = "Schedule not found" });

        if ((schedule.CancelledAt != null) != dto.IsCancelled.Value)
        {
            if (!dto.IsCancelled.Value)
            {
                if (await db.JuniorSignupGroupMembers.AnyAsync(member => member.ScheduleId == scheduleId)
                    && await db.RunSeats.AnyAsync(seat => seat.Run.ScheduleId == scheduleId))
                    return Conflict(new { code = "junior_group_allocated_time" });
                if (await OverlapsGroupedAllocation(schedule, ScheduleTiming.Windows(schedule).ToArray()))
                    return Conflict(new { code = "junior_group_time_overlap" });
                if (await FindHeroBlockers(schedule, ScheduleTiming.Windows(schedule).Select(window => new ProgrammeWindow(window.Item1, window.Item2)).ToArray()) is { Count: > 0 } blockers)
                    return Conflict(new { code = "hero_shift_overlap", blockers = MayReadRoster ? blockers : [] });
                await ScheduleWriteLock.AcquireRoomsAsync(db);
                var bookings = await ScheduleTiming.LoadRoomBookingsAsync(db, excludingScheduleId: scheduleId);
                var rooms = await db.Runs.AsNoTracking().Where(run => run.ScheduleId == scheduleId)
                    .OrderBy(run => run.Id).Select(run => run.RoomId).ToListAsync();
                var exclusive = schedule.Activity.IsRoomExclusive;
                foreach (var room in rooms)
                {
                    var requested = ScheduleTiming.Bookings(room, schedule.StartTime, schedule.EndTime, exclusive,
                        schedule.AdditionalBlocks);
                    if (!ScheduleTiming.AreRoomsFree(requested, bookings))
                        return Conflict(new { message = "Cannot restore schedule: a retained run's room is occupied" });
                    bookings.AddRange(requested.Where(booking => !schedule.AdditionalBlocks.Any(block =>
                        block.RoomId.HasValue && block.StartTime == booking.Start)));
                }
            }
            await scheduleWrites.SetCancellationAsync(scheduleId, dto.IsCancelled.Value, transaction?.GetDbTransaction());
            logger.LogInformation(
                "Schedule {ScheduleId} cancellation set to {IsCancelled} by user {UserId}",
                scheduleId,
                dto.IsCancelled.Value,
                CurrentUserId()
            );
        }
        if (transaction != null)
            await transaction.CommitAsync();
        var updated = await SchedulesWithRuns().SingleAsync(s => s.Id == scheduleId);
        return Ok(await ToDtoAsync(updated));
    }

    // The previous system aktivitet/editafvikling/:id: ("Opdater"). The checks are the ones for creating a schedule; the
    // schedule itself doesn't count as a duplicate. The previous system leaves the runs and their rooms as they are, also when
    // the times change.
    [HttpPut("{id:int}/schedules/{scheduleId:int}")]
    [ActivityAccess(ActivityAccessMode.Manage, ActivityResource.Activity)]
    public async Task<ActionResult<ScheduleDto>> UpdateSchedule(
        int id,
        int scheduleId,
        [FromBody] UpdateScheduleDto dto
    )
    {
        if (dto.ShowInProgramme is not null && !await ProgrammeAuthentication.CanPublishAsync(db, User, HttpContext?.RequestAborted ?? default))
            return Forbid();
        await using var lease = juniorDaySettings is null ? null : await juniorDaySettings.AcquireWriteLeaseAsync(HttpContext?.RequestAborted ?? default);
        await using var transaction = await ScheduleWriteLock.AcquireAsync(db, scheduleId, lockProgramme: true);
        var schedule = await db
            .Schedules.AsNoTracking().Include(s => s.Activity)
            .Include(s => s.AdditionalBlocks)
            .Include(s => s.Visibility)
            .Include(s => s.Runs)
            .AsSplitQuery()
            .FirstOrDefaultAsync(s => s.Id == scheduleId && s.ActivityId == id);
        if (schedule == null)
            return NotFound(new { message = "Schedule not found" });

        var (isValid, error) = ValidateSchedule(dto.StartTime, dto.EndTime);
        if (!isValid)
            return BadRequest(new { message = error });

        var start = dto.StartTime!.Value.UtcDateTime;
        var end = dto.EndTime!.Value.UtcDateTime;
        var roomId = NormalizeRoomId(dto.RoomId);
        var signup = dto.ShowInSignup ?? schedule.Visibility?.ShowInSignup ?? true;
        var programme = dto.ShowInProgramme ?? schedule.Visibility?.ShowInProgramme ?? true;
        var signupOnly = signup && !programme && (dto.SignupOnly ?? schedule.Visibility?.SignupOnly ?? false);
        if (dto.SignupOnly == true && !signupOnly || signupOnly && roomId is not null)
            return BadRequest(new { code = "signup_only_no_meeting_point" });

        if (await ValidateNewRoom(roomId, schedule.RoomId) is { } roomError)
            return BadRequest(new { message = roomError });

        var briefing = await ResolveBriefing(
            dto.BriefingEnabled, dto.BriefingStartTime, dto.BriefingRoomId, start, schedule
        );
        if (briefing.Error is not null)
            return BadRequest(new { code = briefing.Error });

        if (
            await db.Schedules.AnyAsync(s =>
                s.ActivityId == id && s.Id != scheduleId && s.StartTime == start && s.EndTime == end
            )
        )
        {
            return Conflict(new { message = "The activity already has a schedule with that start and end" });
        }

        if (dto.AdditionalBlocks is { Count: > 10 })
            return BadRequest(new { code = "invalid_additional_schedule_blocks" });

        var previousBlocks = schedule.AdditionalBlocks.OrderBy(b => b.StartTime).ToList();
        List<ScheduleBlock> blocks = previousBlocks;
        if (dto.AdditionalBlocks is not null)
        {
            blocks = [];
            foreach (var block in dto.AdditionalBlocks)
            {
                if (block?.StartTime is not { } blockStart || block.EndTime is not { } blockEnd || blockStart >= blockEnd)
                    return BadRequest(new { code = "invalid_additional_schedule_blocks" });

                var blockRoomId = NormalizeRoomId(block.RoomId);
                var existingRoomId = previousBlocks.FirstOrDefault(b => b.StartTime == blockStart.UtcDateTime)?.RoomId;
                if (await ValidateNewRoom(blockRoomId, existingRoomId) is { } blockRoomError)
                    return BadRequest(new { message = blockRoomError });
                blocks.Add(new ScheduleBlock { StartTime = blockStart.UtcDateTime, EndTime = blockEnd.UtcDateTime, RoomId = blockRoomId });
            }
            blocks.Sort((a, b) => a.StartTime.CompareTo(b.StartTime));
        }

        var previousEnd = end;
        foreach (var block in blocks)
        {
            if (block.StartTime < previousEnd)
                return BadRequest(new { code = "invalid_additional_schedule_blocks" });
            previousEnd = block.EndTime;
        }

        if (schedule.CancelledAt is null)
        {
            var oldWindows = ScheduleTiming.Windows(schedule).ToHashSet();
            var changed = blocks.Select(block => (block.StartTime, block.EndTime)).Prepend((start, end))
                .Where(window => !oldWindows.Contains(window)).Select(window => new ProgrammeWindow(window.Item1, window.Item2)).ToArray();
            if (await OverlapsGroupedAllocation(schedule, changed.Select(window => (window.Start, window.End)).ToArray()))
                return Conflict(new { code = "junior_group_time_overlap" });
            if (await FindHeroBlockers(schedule, changed) is { Count: > 0 } blockers)
                return Conflict(new { code = "hero_shift_overlap", blockers = MayReadRoster ? blockers : [] });
        }

        if (schedule.CancelledAt is null && (previousBlocks.Count > 0 || blocks.Count > 0))
        {
            await ScheduleWriteLock.AcquireRoomsAsync(db);
            var bookings = await ScheduleTiming.LoadRoomBookingsAsync(db, excludingScheduleId: scheduleId);
            foreach (var run in schedule.Runs)
            {
                var requested = ScheduleTiming.Bookings(run.RoomId, start, end, schedule.Activity.IsRoomExclusive, blocks);
                if (!ScheduleTiming.AreRoomsFree(requested, bookings))
                    return Conflict(new { code = "additional_schedule_block_room_occupied" });
                bookings.AddRange(requested.Where(booking =>
                    !blocks.Any(block => block.RoomId.HasValue && block.StartTime == booking.Start)));
            }
        }

        if (schedule.CancelledAt is null && schedule.Activity.IsTimeExclusive && (blocks.Count > 0 || previousBlocks.Count > 0))
        {
            var oldWindows = ScheduleTiming.Windows(schedule).ToHashSet();
            var changedWindows = blocks.Select(block => (block.StartTime, block.EndTime))
                .Prepend((start, end)).Where(window => !oldWindows.Contains(window)).ToList();
            if (changedWindows.Count > 0)
            {
                var participants = await db.RunSeats.AsNoTracking().Where(seat => seat.Run.ScheduleId == scheduleId)
                    .Select(seat => new ParticipantSpotIdentity(seat.ParticipantId, seat.Participant.OrganizerAreaId, seat.Participant.GameActivityId)).Distinct().ToListAsync();
                if (participants.Count > 0)
                {
                    if (db.Database.IsNpgsql())
                    {
                        var ids = participants.Select(participant => participant.Id).Order().ToArray();
                        await db.Database.ExecuteSqlInterpolatedAsync(
                            $"SELECT 1 FROM participants WHERE \"Id\" = ANY({ids}) ORDER BY \"Id\" FOR UPDATE");
                    }

                    var spots = await ParticipantSpots.LoadManyAsync(db, participants);
                    var busy = ParticipantSpots.BusyPeriods(spots.Values.SelectMany(rows => rows)
                        .Where(spot => !spot.IsCancelled && spot.ScheduleId != scheduleId))
                        .ToList();
                    if (changedWindows.Any(window => RunRules.IsBusyBetween(busy, window.Item1, window.Item2)))
                        return Conflict(new { code = "additional_schedule_block_participant_occupied" });
                }
            }
        }

        try
        {
            var juniorSettings = await JuniorGroupingSettings();
            await scheduleWrites.UpdateAsync(scheduleId, new(start, end, roomId, briefing.StartTime, briefing.RoomId, dto.ShowInSignup, dto.ShowInProgramme, juniorSettings?.Cutoff, juniorSettings, dto.SignupOnly),
                dto.AdditionalBlocks is null ? null : blocks.Select(b => new ScheduleBlockDraft(b.StartTime, b.EndTime, b.RoomId)).ToArray(),
                transaction?.GetDbTransaction());
        }
        catch (ScheduleVisibilityConflictException)
        {
            return BadRequest(new { code = "signup_only_no_meeting_point" });
        }
        catch (JuniorSignupGroupConflictException groupConflict)
        {
            return Conflict(new { code = groupConflict.Code });
        }
        if (transaction is not null)
            await transaction.CommitAsync();

        logger.LogInformation(
            "Schedule {ScheduleId} for activity {ActivityId} updated by user {UserId}",
            scheduleId,
            id,
            CurrentUserId()
        );

        var updated = await SchedulesWithRuns().FirstAsync(s => s.Id == scheduleId);
        return Ok(await ToDtoAsync(updated));
    }

    // The previous system aktivitet/sletafvikling/:id:. The foreign keys on the runs make the previous system refuse to delete a schedule
    // that has runs (with a generic error page); here that is checked first so the user is told why.
    // Unlike creating and updating, the previous system doesn't touch the activity's updated time when deleting.
    [HttpDelete("{id:int}/schedules/{scheduleId:int}")]
    [ActivityAccess(ActivityAccessMode.Manage, ActivityResource.Activity)]
    public async Task<IActionResult> DeleteSchedule(int id, int scheduleId)
    {
        await using var lease = juniorDaySettings is null ? null : await juniorDaySettings.AcquireWriteLeaseAsync(HttpContext?.RequestAborted ?? default);
        var schedule = await db.Schedules.FirstOrDefaultAsync(s => s.Id == scheduleId && s.ActivityId == id);
        if (schedule == null)
            return NotFound(new { message = "Schedule not found" });

        if (await db.Runs.AnyAsync(r => r.ScheduleId == scheduleId))
        {
            return Conflict(new { message = ScheduleHasRunsMessage });
        }

        // The previous system's foreign key from deltagere_tilmeldinger refuses it too (agreed 2026-11-13). The reason tells the
        // page which message to show.
        if (await db.ScheduleSignups.AnyAsync(s => s.ScheduleId == scheduleId))
        {
            return Conflict(new { message = "Schedule has signups and cannot be deleted", reason = "signups" });
        }

        if (await references.HasScenarioBallotsAsync(scheduleId, HttpContext?.RequestAborted ?? default))
        {
            return Conflict(new { message = "Schedule has scenario ballots and cannot be deleted", reason = "ballots" });
        }

        try
        {
            await scheduleWrites.DeleteAsync(scheduleId);
        }
        catch (JuniorSignupGroupConflictException groupConflict)
        {
            return Conflict(new { code = groupConflict.Code });
        }
        catch (DbUpdateException)
        {
            // A run or a signup was added to the schedule at the same time (both are RESTRICT)
            return Conflict(new { message = ScheduleHasRunsMessage });
        }

        logger.LogInformation(
            "Schedule {ScheduleId} for activity {ActivityId} deleted by user {UserId}",
            scheduleId,
            id,
            CurrentUserId()
        );

        return Ok(new { message = "Schedule deleted successfully" });
    }

    // The previous system aktivitet/opretafvikling/:aktivitet_id:
    [HttpPost("{id:int}/schedules")]
    [ActivityAccess(ActivityAccessMode.Manage, ActivityResource.Activity)]
    public async Task<ActionResult<ScheduleDto>> CreateSchedule(int id, [FromBody] CreateScheduleDto dto)
    {
        // False on a new occurrence is the fail-closed default; it does not withdraw an existing programme item.
        if (dto.ShowInProgramme == true && !await ProgrammeAuthentication.CanPublishAsync(db, User, HttpContext?.RequestAborted ?? default))
            return Forbid();
        if (!await db.Activities.AnyAsync(a => a.Id == id))
            return NotFound(new { message = "Activity not found" });
        await using var lease = juniorDaySettings is null ? null : await juniorDaySettings.AcquireWriteLeaseAsync(HttpContext?.RequestAborted ?? default);

        var (isValid, error) = ValidateSchedule(dto.StartTime, dto.EndTime);
        if (!isValid)
            return BadRequest(new { message = error });

        var start = dto.StartTime!.Value.UtcDateTime;
        var end = dto.EndTime!.Value.UtcDateTime;
        var roomId = NormalizeRoomId(dto.RoomId);
        if (dto.SignupOnly == true && (dto.ShowInSignup == false || dto.ShowInProgramme == true || roomId is not null))
            return BadRequest(new { code = "signup_only_no_meeting_point" });

        if (await ValidateNewRoom(roomId) is { } roomError)
            return BadRequest(new { message = roomError });

        var briefing = await ResolveBriefing(dto.BriefingEnabled, dto.BriefingStartTime, dto.BriefingRoomId, start);
        if (briefing.Error is not null)
            return BadRequest(new { code = briefing.Error });

        // The previous system refuses a second schedule with the same start and end for the activity
        if (await db.Schedules.AnyAsync(s => s.ActivityId == id && s.StartTime == start && s.EndTime == end))
        {
            return Conflict(new { message = "The activity already has a schedule with that start and end" });
        }

        int scheduleId;
        try
        {
            var juniorSettings = await JuniorGroupingSettings();
            scheduleId = await scheduleWrites.CreateAsync(id, new(start, end, roomId, briefing.StartTime, briefing.RoomId, dto.ShowInSignup, dto.ShowInProgramme, juniorSettings?.Cutoff, juniorSettings, dto.SignupOnly));
        }
        catch (ScheduleVisibilityConflictException)
        {
            return BadRequest(new { code = "signup_only_no_meeting_point" });
        }
        catch (JuniorSignupGroupConflictException groupConflict)
        {
            return Conflict(new { code = groupConflict.Code });
        }

        logger.LogInformation(
            "Schedule {ScheduleId} for activity {ActivityId} created by user {UserId}",
            scheduleId,
            id,
            CurrentUserId()
        );

        var created = await db
            .Schedules.AsNoTracking()
            .Include(s => s.Activity)
            .Include(s => s.Room)
            .Include(s => s.BriefingRoom)
            .Include(s => s.Visibility)
            .FirstAsync(s => s.Id == scheduleId);

        return CreatedAtAction(nameof(GetSchedules), new { id }, await ToDtoAsync(created));
    }

    // The previous system only creates or updates the schedule when both times are posted and start is before end.
    // Returns whether the input is valid and, if not, why.
    private static (bool IsValid, string Error) ValidateSchedule(DateTimeOffset? startTime, DateTimeOffset? endTime)
    {
        if (startTime == null || endTime == null)
            return (false, "Start and end are required");
        if (startTime >= endTime)
            return (false, "Start must be before end");

        return (true, string.Empty);
    }

    private async Task<(DateTimeOffset? StartTime, int? RoomId, string? Error)> ResolveBriefing(
        bool? enabled,
        DateTimeOffset? briefingStart,
        int? briefingRoomId,
        DateTime occurrenceStart,
        Schedule? current = null
    )
    {
        if (enabled == false)
            return (null, null, null);

        // Older callers don't send briefing fields. Their edits must not clear an existing briefing.
        if (enabled is null && briefingStart is null && briefingRoomId is null)
        {
            briefingStart = current?.BriefingStartTime;
            briefingRoomId = current?.BriefingRoomId;
            if (briefingStart is null && briefingRoomId is null)
                return (null, null, null);
        }

        if (briefingStart is null || briefingRoomId is null or <= 0)
            return (null, null, "briefing_time_and_room_required");
        if (briefingStart.Value.UtcDateTime >= occurrenceStart)
            return (null, null, "briefing_must_precede_occurrence");
        var bookable = await roomFacts.ReadBookabilityAsync(briefingRoomId.Value);
        if (bookable is null)
            return (null, null, "briefing_room_not_found");
        if (bookable == false && briefingRoomId != current?.BriefingRoomId)
            return (null, null, "briefing_room_not_bookable");

        return (briefingStart.Value.ToUniversalTime(), briefingRoomId, null);
    }

    // A room made unbookable later may stay assigned, but cannot be chosen for a new assignment.
    private async Task<string?> ValidateNewRoom(int? roomId, int? currentRoomId = null)
    {
        if (roomId == null || roomId == currentRoomId)
            return null;

        var bookable = await roomFacts.ReadBookabilityAsync(roomId.Value);
        return bookable switch
        {
            null => "Unknown room",
            false => "Room is not bookable",
            _ => null,
        };
    }

    // The previous system stores intval(lokale_id), and 0 means no meeting room
    private static int? NormalizeRoomId(int? roomId) => roomId is null or 0 ? null : roomId;

    // Schedules with what ToDto needs: the activity, the meeting room and the runs with their rooms and seats
    private IQueryable<Schedule> SchedulesWithRuns() =>
        db
            .Schedules.AsNoTracking()
            .Include(s => s.Activity)
            .Include(s => s.Room)
            .Include(s => s.BriefingRoom)
            .Include(s => s.AdditionalBlocks)
                .ThenInclude(b => b.Room)
            .Include(s => s.Visibility)
            .Include(s => s.Runs)
                .ThenInclude(r => r.Room)
            .Include(s => s.Runs)
                .ThenInclude(r => r.Seats)
                    .ThenInclude(seat => seat.Participant)
            .AsSplitQuery();

    private async Task<ScheduleDto> ToDtoAsync(Schedule schedule) =>
        ToDto(
            schedule,
            MayManageTeams
                ? await _karma.CalculateAsync(schedule.Runs.SelectMany(r => r.Seats).Select(s => s.ParticipantId))
                : null,
            MayReadRoster
        );

    private static ScheduleDto ToDto(Schedule s, IReadOnlyDictionary<int, int>? karma, bool mayReadRoster) =>
        new(
            s.Id,
            s.ActivityId,
            s.StartTime,
            s.EndTime,
            s.RoomId,
            s.Room?.Name,
            s.Runs.OrderBy(r => r.Number).ThenBy(r => r.Id).Select(r => RunsController.ToDto(r, s, karma, mayReadRoster)).ToList(),
            s.CancelledAt != null,
            s.CancelledAt,
            s.BriefingStartTime,
            s.BriefingRoomId,
            s.BriefingRoom?.Name,
            s.AdditionalBlocks.OrderBy(block => block.StartTime)
                .Select(block => new ScheduleBlockDto(block.StartTime, block.EndTime, block.RoomId, block.Room?.Name))
                .ToList(),
            s.Visibility?.ShowInSignup ?? true,
            s.Visibility?.ShowInProgramme ?? true,
            s.Visibility?.SignupOnly ?? false
        );

    private async Task<bool> OverlapsGroupedAllocation(Schedule schedule, IReadOnlyCollection<(DateTime Start, DateTime End)> windows)
    {
        if (windows.Count == 0 || !JuniorAssignmentRules.RequiresTime(schedule.Activity)) return false;
        var participantIds = db.RunSeats.Where(seat => seat.Run.ScheduleId == schedule.Id).Select(seat => seat.ParticipantId);
        var groupedSchedules = await db.Schedules.AsNoTracking().Include(row => row.AdditionalBlocks)
            .Where(row => row.Id != schedule.Id && row.CancelledAt == null
                && db.JuniorSignupGroupMembers.Any(member => member.ScheduleId == row.Id)
                && row.Runs.Any(run => run.Seats.Any(seat => participantIds.Contains(seat.ParticipantId)))).ToListAsync();
        return groupedSchedules.Any(grouped => ScheduleTiming.Windows(grouped).Any(other =>
            windows.Any(window => RunRules.Overlaps(window.Start, window.End, other.Start, other.End))));
    }

    private async Task<IReadOnlyList<HeroBlocker>> FindHeroBlockers(Schedule schedule, IReadOnlyCollection<ProgrammeWindow> windows)
    {
        if (windows.Count == 0 || !(schedule.Activity.IsTimeExclusive || schedule.Activity.Type is ActivityType.Scenario or ActivityType.BoardGame))
            return [];
        var participantIds = await db.RunSeats.AsNoTracking().Where(seat => seat.Run.ScheduleId == schedule.Id)
            .Select(seat => seat.ParticipantId).Distinct().ToArrayAsync();
        return await programmeConflicts.FindHeroBlockersAsync(participantIds, windows);
    }

}
