using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
using Fastasys.ApiService.Modules.Activities.Contracts;
using System.Linq.Expressions;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Activities.Programme;

// One of the participant's spots (the previous system Pladser or SpecialSpot): a seat on a run, or a designer row without a run
internal sealed record ParticipantSpot(
    int ActivityId,
    string Title,
    string TitleEnglish,
    bool IsTimeExclusive,
    DateTime Start,
    DateTime End,
    ParticipantActivityRole Role,
    int? RunId,
    int? RunNumber,
    string? RoomName,
    string? RoomLocation,
    // The schedule was cancelled (a Fastasys addition; the previous system has no cancellation). Only the price uses it.
    bool IsCancelled,
    IReadOnlyList<ScheduleWindow>? AdditionalBlocks = null, int? ScheduleId = null, ActivityType? Type = null);

// The previous system Deltagere::getPladser, used by the Aktiviteter box, the seat editor and isBusyBetween
internal static class ParticipantSpots
{
    // The participant's seats on runs, by start time. For a Brætspilsdesigner (work_area 2) the previous system adds a "designer"
    // row for every schedule of their own game (game_id; getDesignerDuties) and a "spiller" row for every schedule of
    // the activities with automatic signup for designers (getAutoSpots). It does that only for work_area 2:
    // getAutoSpots also knows authors and other designer areas, but getPladser never asks for them.
    // TODO: the user decided (2026-11-13) to keep this legacy behaviour for now and add the automatic signups for
    // authors (the previous system work_area 1, 54-56, auto_signup_category 'author') and the other designer areas (17-19) later.
    // The previous system never uses the 'all' and 'organizer' categories either. The organizer area ids were renumbered in
    // Fastasys, so map 54-56 and 17-19 to the new ids first.
    // The rows are then sorted by start time. PHP's uasort is stable, so at equal times the seats come first, then
    // the designer rows, then the automatic ones.
    public static async Task<List<ParticipantSpot>> LoadAsync(FastasysDbContext db, ParticipantSpotIdentity p) =>
        (await LoadManyAsync(db, [p]))[p.Id];

    // The same for several participants at once, with one query for each kind of spot (the activity page's signup
    // table needs it for every participant on it)
    public static async Task<Dictionary<int, List<ParticipantSpot>>> LoadManyAsync(FastasysDbContext db, IReadOnlyCollection<ParticipantSpotIdentity> participants)
    {
        var ids = participants.Select(p => p.Id).ToList();
        var seats = await db.RunSeats
            .AsNoTracking()
            .Where(s => ids.Contains(s.ParticipantId))
            .OrderBy(s => s.Run.Schedule.StartTime)
            .ThenBy(s => s.RunId)
            .Select(s => new
            {
                s.ParticipantId,
                Spot = new ParticipantSpot(
                    s.Run.Schedule.ActivityId,
                    s.Run.Schedule.Activity.Title,
                    s.Run.Schedule.Activity.TitleEnglish,
                    s.Run.Schedule.Activity.IsTimeExclusive,
                    s.Run.Schedule.StartTime,
                    s.Run.Schedule.EndTime,
                    s.Role == RunSeatRole.Player ? ParticipantActivityRole.Player : ParticipantActivityRole.GameMaster,
                    s.RunId,
                    s.Run.Number,
                    s.Run.Room.Name,
                    s.Run.Room.Location,
                    s.Run.Schedule.CancelledAt != null,
                    s.Run.Schedule.AdditionalBlocks.Select(block => new ScheduleWindow(block.StartTime, block.EndTime))
                        .ToList(), s.Run.ScheduleId, s.Run.Schedule.Activity.Type)
            })
            .ToListAsync();

        var designers = participants.Where(p => p.OrganizerAreaId == OrganizerAreaIds.BoardGameDesignerId).ToList();
        var gameIds = designers.Where(p => p.GameActivityId != null).Select(p => p.GameActivityId!.Value).Distinct().ToList();
        var ownGames = gameIds.Count == 0
            ? []
            : await SchedulesAsSpotsAsync(db, s => gameIds.Contains(s.ActivityId), ParticipantActivityRole.Designer);
        var automatic = designers.Count == 0
            ? []
            : await SchedulesAsSpotsAsync(
                db, s => s.Activity.AutoSignupCategory == AutoSignupCategory.Designer, ParticipantActivityRole.Player);

        return participants.ToDictionary(p => p.Id, p =>
        {
            var own = seats.Where(s => s.ParticipantId == p.Id).Select(s => s.Spot).ToList();
            if (p.OrganizerAreaId != OrganizerAreaIds.BoardGameDesignerId)
            {
                return own;
            }

            var ownGame = p.GameActivityId is int gameId ? ownGames.Where(s => s.ActivityId == gameId) : [];

            // OrderBy is stable, like uasort
            return own.Concat(ownGame).Concat(automatic).OrderBy(a => a.Start).ToList();
        });
    }

    // The previous system Deltagere::isBusyBetween's busy periods: the spots on time-exclusive activities
    public static IEnumerable<(DateTime Start, DateTime End)> BusyPeriods(IEnumerable<ParticipantSpot> spots, bool includeAllGames = false) =>
        spots.Where(spot => spot.IsTimeExclusive || includeAllGames && spot.Type is ActivityType.Scenario or ActivityType.BoardGame).SelectMany(spot =>
            (spot.AdditionalBlocks ?? []).Select(block => (block.StartsAt, block.EndsAt))
                .Prepend((spot.Start, spot.End)));

    // Spots for schedules the participant has no seat on (the previous system SpecialSpot): no run, and the schedule's meeting room
    private static async Task<List<ParticipantSpot>> SchedulesAsSpotsAsync(
        FastasysDbContext db, Expression<Func<Schedule, bool>> filter, ParticipantActivityRole role) =>
        await db.Schedules
            .AsNoTracking()
            .Where(filter)
            .OrderBy(s => s.Id)
            .Select(s => new ParticipantSpot(
                s.ActivityId,
                s.Activity.Title,
                s.Activity.TitleEnglish,
                s.Activity.IsTimeExclusive,
                s.StartTime,
                s.EndTime,
                role,
                null,
                null,
                s.Room != null ? s.Room.Name : null,
                s.Room != null ? s.Room.Location : null,
                s.CancelledAt != null,
                s.AdditionalBlocks.Select(block => new ScheduleWindow(block.StartTime, block.EndTime)).ToList(), s.Id, s.Activity.Type))
            .ToListAsync();
}
