using Fastasys.ApiService.Conventions;
using Fastasys.ApiService.ReadProjections.Activities;
using Fastasys.ApiService.Modules.Activities.Programme;
using Fastasys.ApiService.Modules.Activities.Authorization;
using Fastasys.ApiService.Modules.Activities.Domain;
using Fastasys.ApiService.Modules.Activities.Karma;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Fastasys.ApiService.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Activities.Pool;

// The "Tilmeldinger" table under one schedule of the previous system activity page (visaktivitet.phtml, .afviklingsbox-signups)
public record ScheduleSignupsDto(int ScheduleId, IReadOnlyList<SignupPoolRowDto> Signups, int? JuniorSignupGroupId = null);

// A row of the table. The previous system shows: an SL icon for a game master wish, the name (linked to the participant), Pri,
// karma, age, a heart, a language flag and a note icon; hovering the row shows the language, age, wanted activities
// and the note.
// - Name is the chosen name (agreed 2026-11-21; the previous system shows fornavn and efternavn).
// - Karma is the participant's current total, the same as the runs show (KarmaService).
// - Age is null when the birth date is unknown.
// - Language is "dk", "uk" or null (see SignupPoolLanguage.LanguageFlag); ActivityLanguages is what the hover shows.
// - DesiredActivitiesReached is the heart: null for none, true for a filled one, false for an empty one.
// - Note is the participant's "Andre kommentarer"; only users who may edit participants get it (null otherwise).
// - IsOnTeam rows are hidden. IsBusy and IsLocked rows can't be dragged; IsDoubleBooked rows get a dashed border.
public record SignupPoolRowDto(
    int ParticipantId,
    string Name,
    RunSeatRole Role,
    int Priority,
    int? Karma,
    int? Age,
    string? Language,
    IReadOnlyList<ParticipantLanguage> ActivityLanguages,
    int DesiredActivities,
    bool? DesiredActivitiesReached,
    string? Note,
    bool IsOnTeam,
    bool IsBusy,
    bool IsLocked,
    bool IsDoubleBooked);

// The previous system ActivityController::visAktivitet's signup tables (with ActivityModel::getDoubleBookings and
// getDesiredActivityStats). Everyone who can see the activity page sees them, as in the previous system. Placing a participant on a
// run by dragging uses the runs' seat endpoints (the previous system groups/scheduleparticipant).
[ApiController]
[Route("api/activities/{activityId:int}/signups")]
[Authorize]
public class ActivitySignupsController : ControllerBase
{
    private readonly FastasysDbContext _db;
    private readonly IAuthorizationService _authorization;
    private readonly KarmaService _karma;

    public ActivitySignupsController(FastasysDbContext db, IAuthorizationService authorization, KarmaService karma)
    {
        _db = db;
        _authorization = authorization;
        _karma = karma;
    }

    // One table per schedule, in the activity page's order (start, then id)
    [HttpGet]
    [ActivityAccess(ActivityAccessMode.Roster, ActivityResource.ActivityId)]
    public async Task<ActionResult<IReadOnlyList<ScheduleSignupsDto>>> Get(int activityId)
    {
        var activity = await _db.Activities.AsNoTracking().FirstOrDefaultAsync(a => a.Id == activityId);
        if (activity == null) return NotFound(new { message = "Activity not found" });

        // The notes are for participant editors, as in the participant list
        var mayReadNotes = ActivityAccess.Current(ControllerContext.HttpContext)?.CanEditParticipants ?? (await _authorization.AuthorizeAsync(User, "ParticipantManagement")).Succeeded;

        var schedules = await _db.Schedules
            .AsNoTracking()
            .Where(s => s.ActivityId == activityId)
            .OrderBy(s => s.StartTime)
            .ThenBy(s => s.Id)
            .Select(s => new
            {
                s.Id,
                s.StartTime,
                s.EndTime,
                Available = s.CancelledAt == null && (s.Visibility == null || s.Visibility.ShowInSignup),
                GroupId = _db.JuniorSignupGroupMembers.Where(member => member.ScheduleId == s.Id).Select(member => (int?)member.GroupId).SingleOrDefault(),
                Blocks = s.AdditionalBlocks.Select(block => new ScheduleWindow(block.StartTime, block.EndTime)).ToList()
            })
            .ToListAsync();
        var scheduleIds = schedules.Select(s => s.Id).ToList();

        var wishes = await _db.ScheduleSignups
            .AsNoTracking()
            .Where(w => scheduleIds.Contains(w.ScheduleId) && !w.Participant.IsAnnulled)
            .Select(w => new { w.ScheduleId, w.ParticipantId, w.Role, w.Priority })
            .ToListAsync();
        var groupIds = schedules.Where(schedule => schedule.GroupId.HasValue).Select(schedule => schedule.GroupId!.Value).Distinct().ToArray();
        var groupedWishes = await _db.JuniorSignupGroupWishes.AsNoTracking()
            .Where(wish => groupIds.Contains(wish.GroupId) && !wish.Participant.IsAnnulled)
            .Select(wish => new { wish.GroupId, wish.ParticipantId, wish.Role, wish.Priority }).ToListAsync();
        wishes.AddRange(schedules.Where(schedule => schedule.GroupId.HasValue)
            .SelectMany(schedule => groupedWishes.Where(wish => wish.GroupId == schedule.GroupId)
                .Select(wish => new { ScheduleId = schedule.Id, wish.ParticipantId, wish.Role, wish.Priority })));
        var participantIds = wishes.Select(w => w.ParticipantId).Distinct().ToList();
        var participants = await ActivityPoolParticipant.From(_db.Participants.AsNoTracking()
            .Where(p => participantIds.Contains(p.Id)), mayReadNotes).ToDictionaryAsync(p => p.Id);

        // Seats on the activity's runs (on-team), all player seats (the heart) and all wishes with their times
        // (double bookings)
        var activitySeats = await _db.RunSeats
            .AsNoTracking()
            .Where(s => s.Run.Schedule.ActivityId == activityId)
            .Select(s => new { s.ParticipantId, s.Run.ScheduleId, s.Role, Active = s.Run.Schedule.CancelledAt == null })
            .ToListAsync();
        var playerSeats = (await _db.RunSeats
                .AsNoTracking()
                .Where(s => participantIds.Contains(s.ParticipantId) && s.Role == RunSeatRole.Player)
                .Select(s => s.ParticipantId)
                .ToListAsync())
            .CountBy(id => id)
            .ToDictionary(c => c.Key, c => c.Value);
        var allWishes = await _db.ScheduleSignups
            .AsNoTracking()
            .Where(w => participantIds.Contains(w.ParticipantId))
            .Select(w => new
            {
                w.ParticipantId,
                w.ScheduleId,
                w.Role,
                w.Schedule.StartTime,
                w.Schedule.EndTime,
                Blocks = w.Schedule.AdditionalBlocks.Select(block => new ScheduleWindow(block.StartTime, block.EndTime)).ToList()
            })
            .ToListAsync();
        var spots = await ParticipantSpots.LoadManyAsync(_db, participants.Values.Select(p => p.SpotIdentity).ToList());
        var karma = (ActivityAccess.Current(ControllerContext.HttpContext)?.Teams ?? TeamPlacementAccess.CanManage(ControllerContext.HttpContext?.User))
            ? await _karma.CalculateAsync(participantIds)
            : null;
        var today = ConventionTime.DateFromUtc(DateTime.UtcNow);

        bool IsDoubleBooked(int participantId, int scheduleId, IReadOnlyList<ScheduleWindow> windows) =>
            allWishes.Any(w => w.ParticipantId == participantId && w.ScheduleId == scheduleId && w.Role == RunSeatRole.GameMaster)
            && allWishes.Any(w => w.ParticipantId == participantId && w.ScheduleId != scheduleId
                && w.Blocks.Prepend(new(w.StartTime, w.EndTime)).Any(other => windows.Any(window =>
                    SignupRules.OverlapsForDoubleBooking(window.StartsAt, window.EndsAt, other.StartsAt, other.EndsAt))));

        return Ok(schedules.Select(schedule => new ScheduleSignupsDto(
            schedule.Id,
            wishes
                .Where(w => w.ScheduleId == schedule.Id)
                // The previous system Afviklinger::getSignupByType: game masters first, then by priority
                .OrderBy(w => w.Role == RunSeatRole.GameMaster ? 0 : 1)
                .ThenBy(w => w.Priority)
                .ThenBy(w => w.ParticipantId)
                .Select(w =>
                {
                    var p = participants[w.ParticipantId];
                    var isOnTeam = schedule.GroupId.HasValue
                        ? activitySeats.Any(seat => seat.ParticipantId == p.Id && seat.Active
                            && schedules.Any(member => member.Id == seat.ScheduleId && member.GroupId == schedule.GroupId))
                        : SignupRules.IsOnTeam(
                        activitySeats.Any(s => s.ParticipantId == p.Id && s.ScheduleId == schedule.Id),
                        w.Role,
                        activitySeats.Any(s => s.ParticipantId == p.Id && s.Role == RunSeatRole.Player),
                        activity.IsReplayable);
                    var windows = schedule.Blocks.Prepend(new(schedule.StartTime, schedule.EndTime)).ToList();
                    var periods = schedule.GroupId.HasValue
                        ? ParticipantSpots.BusyPeriods(spots[p.Id].Where(spot => !spot.IsCancelled
                            && JuniorAssignmentRules.RequiresTime(spot.Type, spot.IsTimeExclusive)).Select(spot => spot with { IsTimeExclusive = true }))
                        : ParticipantSpots.BusyPeriods(spots[p.Id]);
                    var isBusy = !isOnTeam && ((schedule.GroupId.HasValue && !schedule.Available)
                        || (activity.IsTimeExclusive || schedule.GroupId.HasValue) && windows.Any(window =>
                            RunRules.IsBusyBetween(periods, window.StartsAt, window.EndsAt)));
                    var note = mayReadNotes && !string.IsNullOrWhiteSpace(p.CommentNote) ? p.CommentNote.Trim() : null;

                    return new SignupPoolRowDto(
                        p.Id,
                        p.DisplayName(),
                        w.Role,
                        w.Priority,
                        karma?.GetValueOrDefault(p.Id),
                        ParticipantRules.AgeOn(p.BirthDate, today),
                        SignupPoolLanguage.LanguageFlag(p.ActivityLanguages),
                        p.ActivityLanguages,
                        p.DesiredActivities,
                        SignupRules.DesiredActivitiesReached(p.DesiredActivities, playerSeats.GetValueOrDefault(p.Id)),
                        note,
                        isOnTeam,
                        isBusy,
                        p.IsActivityLocked,
                        !schedule.GroupId.HasValue && IsDoubleBooked(p.Id, schedule.Id, windows));
                })
                .ToList(), schedule.GroupId))
            .ToList());
    }
}
