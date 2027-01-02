using Fastasys.ApiService.Modules.Activities.Wishes;
using Fastasys.ApiService.Modules.Activities.Programme;
using Fastasys.ApiService.ReadProjections.Activities;
using Fastasys.ApiService.Modules.Activities.Authorization;
using Fastasys.ApiService.Modules.Activities.Schedules;
using Fastasys.ApiService.Modules.Activities.Domain;
using Fastasys.ApiService.Modules.Activities.Contracts;
using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Fastasys.ApiService.Security;
using Fastasys.ApiService.Workflows.Programme;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Fastasys.ApiService.Modules.Activities.Seats;

// The previous system deltager/updateaktivitet/:id: ("Opdater Aktiviteter", the "Ret/slet" link of the Aktiviteter box)
public record ParticipantSeatsDto(
    int ParticipantId,
    // The participant's seats on runs, by start time. The previous system also lists a designer's rows without a run here, but
    // they can't be edited, so they are left out.
    IReadOnlyList<ParticipantSeatDto> Seats,
    // The "Aktivitet" select and what the previous system's AJAX endpoints offer below it
    IReadOnlyList<SeatActivityOptionDto> Activities,
    // "Deltagerens tilmeldinger": the participant's signup wishes, by the schedule's start
    IReadOnlyList<SeatWishDto> Wishes
);

// A row of "Deltagerens tilmeldinger": "{Title} / {TitleEnglish} — {Onsdag 10:00-14:00}, {spiller}, {Priority}.
// prioritet". RunId is the run its "Tilføj" button gives the participant a seat on: the first run of the schedule (id
// order) with room for the role (Afviklinger::getGroupNeeding, ActivityController::ajaxGetRandomHold). It is null, and
// the button is not shown, when no run has room or when the activity is time-exclusive and the participant is busy
// then. The previous system's button never worked (it needs Prototype.js, which the page doesn't load); fixed on 2026-11-13.
public record SeatWishDto(
    int ScheduleId,
    RunSeatRole Role,
    int Priority,
    string Title,
    string TitleEnglish,
    DateTime Start,
    DateTime End,
    int? RunId,
    int? RunNumber);

// A row of the seat list: "{Title} / {TitleEnglish} — {spiller|spilleder}, hold {RunNumber}, {Onsdag 10:00-14:00}"
public record ParticipantSeatDto(
    int RunId,
    int RunNumber,
    RunSeatRole Role,
    string Title,
    string TitleEnglish,
    DateTime Start,
    DateTime End);

// An activity in the "Aktivitet" select ("{Title} / {TitleEnglish}"): those that can be signed up for, by title
public record SeatActivityOptionDto(int Id, string Title, string TitleEnglish, IReadOnlyList<SeatScheduleOptionDto> Schedules);

// A schedule in the "Tid" select (the previous system aktivitet/getafviklinger), in id order. IsBusy disables it.
public record SeatScheduleOptionDto(int Id, DateTime Start, DateTime End, bool IsBusy, IReadOnlyList<SeatRunOptionDto> Runs);

// A run in the "Hold" select (the previous system aktivitet/gethold), in id order. The run is disabled when it can use no more
// players and needs no more game masters; the role select (aktivitet/getholdneeds) disables "Spiller" when
// CanUsePlayers is false and "Spilleder" when NeedsGameMasters is false.
public record SeatRunOptionDto(int Id, int Number, bool CanUsePlayers, bool NeedsGameMasters);

// The list the page posts with "Opdater" (the previous system hold_id[] and type[])
public record UpdateParticipantSeatsDto(IReadOnlyList<ParticipantSeatChoiceDto> Seats);

public record ParticipantSeatChoiceDto(int RunId, RunSeatRole Role);

// What "Opdater" did: whether anything was saved, and the runs in the list that had no room for the role (by id, in
// the list's order)
public record UpdateParticipantSeatsResultDto(bool IsChanged, IReadOnlyList<int> FullRunIds);

// The previous system ParticipantController::updateAktiviteter and ParticipantModel::updateAktiviteter. The previous system lets the roles
// Activity-admin, Infonaut and admin use it (plus one hard-coded e-mail address, which is not ported). Here it takes
// the right to edit participants and the team placement right.
[ApiController]
[Route("api/participants/{participantId:int}/seats")]
[Authorize(Policy = "ParticipantManagement")]
[Authorize(Policy = TeamPlacementAccess.Policy)]
public class ParticipantSeatsController : ControllerBase
{
    // The previous system: "Deltagerens aktiviteter kan ikke ændres." The reason tells it apart from a seat taken at the same time.
    private static readonly object Locked = new { message = "The participant's activities are locked", reason = "locked" };
    private static readonly object Cancelled = new { message = "Schedule is cancelled", reason = "cancelled" };

    private readonly FastasysDbContext _db;
    private readonly ILogger<ParticipantSeatsController> _logger;
    private readonly ProgrammeConflicts _programmeConflicts;
    private readonly IActivityRunWrites _writes;

    public ParticipantSeatsController(FastasysDbContext db, ILogger<ParticipantSeatsController> logger, ProgrammeConflicts programmeConflicts, IActivityRunWrites writes)
    {
        _db = db;
        _logger = logger;
        _programmeConflicts = programmeConflicts;
        _writes = writes;
    }

    // The page. The previous system sends an activity-locked participant back to the participant page with "Deltagerens
    // aktiviteter kan ikke ændres."
    [HttpGet]
    public async Task<ActionResult<ParticipantSeatsDto>> Get(int participantId)
    {
        var participant = await ActivityParticipantFacts.From(_db.Participants.AsNoTracking().Where(p => p.Id == participantId)).FirstOrDefaultAsync();
        if (participant == null) return NotFound(new { message = "Participant not found" });
        if (participant.IsActivityLocked) return Conflict(Locked);

        var spots = await ParticipantSpots.LoadAsync(_db, participant.SpotIdentity);
        var busy = ParticipantSpots.BusyPeriods(spots).ToList();

        var seats = spots
            .Where(s => s.RunId != null)
            .Select(s => new ParticipantSeatDto(
                s.RunId!.Value,
                s.RunNumber!.Value,
                s.Role == ParticipantActivityRole.GameMaster ? RunSeatRole.GameMaster : RunSeatRole.Player,
                s.Title,
                s.TitleEnglish,
                s.Start,
                s.End))
            .ToList();

        var activities = await _db.Activities
            .AsNoTracking()
            .Where(a => a.CanSignUp)
            .Select(a => new
            {
                a.Id,
                a.Title,
                a.TitleEnglish,
                a.IsTimeExclusive,
                a.MaxPlayersPerTeam,
                a.GameMastersPerTeam,
                Schedules = a.Schedules
                    .OrderBy(s => s.Id)
                    .Select(s => new
                    {
                        s.Id,
                        s.StartTime,
                        s.EndTime,
                        Blocks = s.AdditionalBlocks.Select(block =>
                            new ScheduleWindow(block.StartTime, block.EndTime)).ToList(),
                        Runs = s.Runs
                            .OrderBy(r => r.Id)
                            .Select(r => new
                            {
                                r.Id,
                                r.Number,
                                Players = r.Seats.Count(x => x.Role == RunSeatRole.Player),
                                GameMasters = r.Seats.Count(x => x.Role == RunSeatRole.GameMaster)
                            })
                            .ToList()
                    })
                    .ToList()
            })
            .ToListAsync();

        // The previous system sorts the activities with strcmp on navn: byte order, so upper case before lower case and æøå last
        var options = activities
            .OrderBy(a => a.Title, StringComparer.Ordinal)
            .Select(a => new SeatActivityOptionDto(
                a.Id,
                a.Title,
                a.TitleEnglish,
                a.Schedules
                    .Select(s => new SeatScheduleOptionDto(
                        s.Id,
                        s.StartTime,
                        s.EndTime,
                        // The previous system ActivityController::ajaxGetAfviklinger
                        a.IsTimeExclusive && s.Blocks.Prepend(new(s.StartTime, s.EndTime))
                            .Any(window => RunRules.IsBusyBetween(busy, window.StartsAt, window.EndsAt)),
                        s.Runs
                            .Select(r => new SeatRunOptionDto(
                                r.Id,
                                r.Number,
                                RunRules.CanUsePlayers(r.Players, a.MaxPlayersPerTeam),
                                RunRules.NeedsGameMasters(r.GameMasters, a.GameMastersPerTeam)))
                            .ToList()))
                    .ToList()))
            .ToList();

        return Ok(new ParticipantSeatsDto(participantId, seats, options, await LoadWishesAsync(participantId, busy)));
    }

    private async Task<List<SeatWishDto>> LoadWishesAsync(int participantId, List<(DateTime Start, DateTime End)> busy)
    {
        var wishes = await ParticipantSignupRows.LoadAsync(_db, participantId);
        var scheduleIds = wishes.Select(w => w.ScheduleId).Distinct().ToList();
        var runs = await _db.Runs
            .AsNoTracking()
            .Where(r => scheduleIds.Contains(r.ScheduleId))
            .OrderBy(r => r.Id)
            .Select(r => new
            {
                r.Id,
                r.Number,
                r.ScheduleId,
                r.Schedule.Activity.MaxPlayersPerTeam,
                r.Schedule.Activity.GameMastersPerTeam,
                Players = r.Seats.Count(s => s.Role == RunSeatRole.Player),
                GameMasters = r.Seats.Count(s => s.Role == RunSeatRole.GameMaster)
            })
            .ToListAsync();

        var additionalBlocks = (await _db.ScheduleBlocks.AsNoTracking().Where(block => scheduleIds.Contains(block.ScheduleId))
            .ToListAsync()).ToLookup(block => block.ScheduleId);

        return wishes
            .Select(w =>
            {
                var isBusy = w.IsTimeExclusive && (RunRules.IsBusyBetween(busy, w.Start, w.End) ||
                    additionalBlocks[w.ScheduleId].Any(block => RunRules.IsBusyBetween(busy, block.StartTime, block.EndTime)));
                var run = isBusy
                    ? null
                    : runs.FirstOrDefault(r => r.ScheduleId == w.ScheduleId && (w.Role == RunSeatRole.Player
                        ? RunRules.CanUsePlayers(r.Players, r.MaxPlayersPerTeam)
                        : RunRules.NeedsGameMasters(r.GameMasters, r.GameMastersPerTeam)));
                return new SeatWishDto(w.ScheduleId, w.Role, w.Priority, w.Title, w.TitleEnglish, w.Start, w.End, run?.Id, run?.Number);
            })
            .ToList();
    }

    // "Opdater": the previous system ParticipantModel::updateAktiviteter. The posted list replaces the participant's seats:
    // - A seat on a run that is not in the list is removed. An empty list removes every seat.
    // - A run in the list that the participant has no seat on gets a new seat with the first free seat number, if
    //   the run has room for the role (Pladser::setDeltagerPlads).
    // - A seat on a run that is in the list keeps its seat number. If the list has the other role, the role is
    //   changed, if the run has room for it. The previous system matched on hold_id only and kept the old role (fixed 2026-11-21).
    // - A run without room for the role is skipped, and the rest of the list is still saved. The result names the
    //   skipped runs and says whether anything was saved, so the page can say so. The previous system skipped them without telling
    //   anyone and always said "Deltageren blev opdateret." (fixed 2026-11-21).
    // - A cancelled schedule (not in the previous system) gets no new seats and no role changes, like the runs' own seat
    //   endpoint; the whole list is refused. Seats already on it are kept or removed as listed (agreed 2026-11-21).
    // The previous system only greys out busy schedules in the select; it doesn't check them when saving, and neither does this.
    [HttpPut]
    public async Task<ActionResult<UpdateParticipantSeatsResultDto>> Update(int participantId, [FromBody] UpdateParticipantSeatsDto dto)
    {
        var choices = dto.Seats ?? [];
        if (choices.Any(c => !Enum.IsDefined(c.Role))) return BadRequest(new { message = "Unknown role" });
        if (choices.Select(c => c.RunId).Distinct().Count() != choices.Count)
        {
            // The previous system's page never posts a run twice
            return BadRequest(new { message = "A run is listed more than once" });
        }

        var participant = await ActivityParticipantFacts.From(_db.Participants.AsNoTracking().Where(p => p.Id == participantId)).FirstOrDefaultAsync();
        if (participant == null) return NotFound(new { message = "Participant not found" });
        if (participant.IsActivityLocked) return Conflict(Locked);

        var runIds = choices.Select(c => c.RunId).ToList();
        // Cancelling a schedule takes the same lock, so it can't happen between the check below and the save
        var scheduleIds = await _db.Runs.Where(r => runIds.Contains(r.Id)).Select(r => r.ScheduleId).ToListAsync();
        await using var transaction = await ScheduleWriteLock.AcquireAsync(_db, scheduleIds, lockProgramme: true);
        // Serialize staff bulk seat changes with participant signup confirmation. Do not wait while holding
        // schedule/programme locks: confirmation may already hold this participant and other schedule locks.
        if (transaction is not null)
        {
            var locked = await _db.Database.SqlQuery<int>($"""SELECT "Id" AS "Value" FROM participants WHERE "Id" = {participantId} FOR UPDATE SKIP LOCKED""").ToListAsync();
            if (locked.Count == 0)
                return await _db.Participants.AsNoTracking().AnyAsync(row => row.Id == participantId)
                    ? Conflict(new { code = "review_required", message = "Participant is being updated" })
                    : NotFound(new { message = "Participant not found" });
        }
        participant = await ActivityParticipantFacts.From(_db.Participants.AsNoTracking().Where(p => p.Id == participantId)).FirstOrDefaultAsync();
        if (participant == null) return NotFound(new { message = "Participant not found" });
        if (participant.IsActivityLocked) return Conflict(Locked);
        var runs = await _db.Runs.AsNoTracking()
            .Include(r => r.Schedule).ThenInclude(s => s.Activity)
            .Include(r => r.Schedule).ThenInclude(s => s.AdditionalBlocks)
            .Include(r => r.Seats)
            .Where(r => runIds.Contains(r.Id))
            .ToListAsync();
        if (runs.Count != runIds.Count) return BadRequest(new { message = "Unknown run" });

        var currentSeats = await _db.RunSeats.AsNoTracking().Where(s => s.ParticipantId == participantId).ToListAsync();
        if (choices.Any(c => runs.Single(r => r.Id == c.RunId).Schedule.CancelledAt != null
            && currentSeats.SingleOrDefault(s => s.RunId == c.RunId)?.Role != c.Role))
        {
            return Conflict(Cancelled);
        }

        var groupedIds = await _db.JuniorSignupGroupMembers.AsNoTracking().Where(member => scheduleIds.Contains(member.ScheduleId))
            .Select(member => member.ScheduleId).ToArrayAsync();
        if (choices.Any(choice => groupedIds.Contains(runs.Single(run => run.Id == choice.RunId).ScheduleId)
            && currentSeats.SingleOrDefault(seat => seat.RunId == choice.RunId)?.Role != choice.Role))
            return Conflict(new { code = "junior_group_use_assignment" });
        var retainedGroups = runs.Where(run => groupedIds.Contains(run.ScheduleId) && run.Schedule.CancelledAt == null).ToArray();
        if (runs.Any(run => !currentSeats.Any(seat => seat.RunId == run.Id)
            && JuniorAssignmentRules.RequiresTime(run.Schedule.Activity)
            && retainedGroups.Any(group => JuniorAssignmentRules.Overlaps(group.Schedule, run.Schedule))))
            return Conflict(new { code = "junior_group_time_overlap" });

        var additionalWindows = runs.Where(run => !currentSeats.Any(seat => seat.RunId == run.Id)
                && (run.Schedule.Activity.IsTimeExclusive || run.Schedule.Activity.Type is ActivityType.Scenario or ActivityType.BoardGame))
            .SelectMany(run => ScheduleTiming.Windows(run.Schedule).Select(window => new ProgrammeWindow(window.Item1, window.Item2))).ToArray();
        var blockers = await _programmeConflicts.FindHeroBlockersAsync([participantId], additionalWindows);
        if (blockers.Count > 0)
            return Conflict(new { code = "hero_shift_overlap", blockers });

        var removedSeats = currentSeats.Where(s => !runIds.Contains(s.RunId)).ToList();
        var removed = removedSeats.Select(row => new RunSeatRemoval(row.RunId, row.SeatNumber, row.ParticipantId)).ToArray();
        var changed = new List<RunSeatRoleChange>();
        var added = new List<RunSeatDraft>();
        var isChanged = removedSeats.Count > 0;
        var fullRunIds = new List<int>();

        foreach (var choice in choices)
        {
            var currentSeat = currentSeats.SingleOrDefault(s => s.RunId == choice.RunId);
            if (currentSeat?.Role == choice.Role) continue;

            // The run's seats include a current seat of the participant's, in its old role, which doesn't take room
            // from the new role
            var run = runs.Single(r => r.Id == choice.RunId);
            var players = run.Seats.Count(s => s.Role == RunSeatRole.Player);
            var gameMasters = run.Seats.Count(s => s.Role == RunSeatRole.GameMaster);
            if (!RunRules.HasRoomFor(choice.Role, players, gameMasters, run.Schedule.Activity.MaxPlayersPerTeam, run.Schedule.Activity.GameMastersPerTeam))
            {
                fullRunIds.Add(run.Id);
                continue;
            }

            if (currentSeat != null)
            {
                changed.Add(new(currentSeat.RunId, currentSeat.SeatNumber, currentSeat.ParticipantId, choice.Role));
            }
            else
            {
                added.Add(new(run.Id, RunRules.NextSeatNumber(run.Seats.Select(s => s.SeatNumber)), participantId, choice.Role));
            }

            isChanged = true;
        }

        try
        {
            await _writes.ApplySeatsAsync(removed, changed, added, transaction?.GetDbTransaction());
        }
        catch (DbUpdateException)
        {
            // Another seat was taken at the same time (primary key run + seat number, unique run + participant)
            return Conflict(new { message = "Could not update the participant's seats" });
        }

        if (transaction != null) await transaction.CommitAsync();

        if (isChanged)
        {
            _logger.LogInformation("Participant {ParticipantId}'s seats updated by user {UserId}", participantId, CurrentUserId());
        }

        if (fullRunIds.Count > 0)
        {
            _logger.LogInformation("Runs {RunIds} had no room for participant {ParticipantId}", fullRunIds, participantId);
        }

        return Ok(new UpdateParticipantSeatsResultDto(isChanged, fullRunIds));
    }

    private string? CurrentUserId() => User?.FindFirstValue(ClaimTypes.NameIdentifier);
}
