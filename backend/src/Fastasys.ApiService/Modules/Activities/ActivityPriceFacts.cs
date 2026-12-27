using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Activities;

internal sealed class ActivityPriceFacts(FastasysDbContext db) : IActivityPriceFacts
{
    public async Task<(decimal Wishes, decimal Assigned)> ReadAsync(int participantId, int? organizerAreaId, int? gameActivityId, CancellationToken ct)
    {
        // The previous system has no cancelled schedules. Wishes and spots on a cancelled schedule cost nothing (the user,
        // 2026-12-05).

        // calcActivities(true): the signup wishes (deltagere_tilmeldinger)
        var signups = await db.ScheduleSignups
            .AsNoTracking()
            .Where(s => s.ParticipantId == participantId && s.Schedule.CancelledAt == null)
            .Select(s => new PriceRules.ActivityRow(s.Role == RunSeatRole.Player, s.Schedule.Activity.Price))
            .ToListAsync(ct);

        // calcActivities(false): the spots of the Aktiviteter box (Deltagere::getPladser), with a designer's automatic
        // spots
        var spots = (await ParticipantSpots.LoadAsync(db, new Participant { Id = participantId, OrganizerAreaId = organizerAreaId, GameActivityId = gameActivityId })).Where(s => !s.IsCancelled).ToList();
        var activityIds = spots.Select(s => s.ActivityId).Distinct().ToList();
        var activityPrices = await db.Activities
            .AsNoTracking()
            .Where(a => activityIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, a => a.Price, ct);
        var assigned = spots
            .Select(s => new PriceRules.ActivityRow(s.Role == ParticipantActivityRole.Player, activityPrices[s.ActivityId]))
            .ToList();

        return (PriceRules.Activities(signups), PriceRules.Activities(assigned));
    }

    public async Task<IReadOnlyList<ActivityAccountingFact>> ReadAccountingAsync(CancellationToken ct)
    {
        // Match ParticipantPrices.CheckInTotal: assigned player spots, not signup wishes or hosts.
        var seats = await db.RunSeats.AsNoTracking()
            .Where(s => s.Role == RunSeatRole.Player && s.Run.Schedule.CancelledAt == null
                && !s.Participant.IsAnnulled && s.Run.Schedule.Activity.Price != 0)
            .GroupBy(s => new { s.Run.Schedule.Activity.Title, s.Run.Schedule.Activity.TitleEnglish, s.Run.Schedule.Activity.Price })
            .Select(g => new ActivityAccountingFact(
                g.Key.Title, g.Key.TitleEnglish, g.Count(), (decimal)g.Key.Price * g.Count()
            )).ToListAsync(ct);

        // A designer's automatic player spots are also charged by ParticipantSpots/ParticipantPrices.
        var designers = await db.Participants.CountAsync(
            p => !p.IsAnnulled && p.OrganizerAreaId == OrganizerAreaIds.BoardGameDesignerId, ct);
        if (designers > 0)
        {
            var automatic = await db.Schedules.AsNoTracking()
                .Where(s => s.CancelledAt == null && s.Activity.AutoSignupCategory == AutoSignupCategory.Designer && s.Activity.Price != 0)
                .Select(s => new { s.Activity.Title, s.Activity.TitleEnglish, s.Activity.Price }).ToListAsync(ct);
            seats.AddRange(automatic.Select(s => new ActivityAccountingFact(
                s.Title, s.TitleEnglish, designers, (decimal)s.Price * designers
            )));
        }

        return seats;
    }

    public async Task<IReadOnlyDictionary<int, decimal>> ReadActiveWishesAsync(CancellationToken ct) =>
        await db.ScheduleSignups.AsNoTracking()
            .Where(s => !s.Participant.IsAnnulled && s.Role == RunSeatRole.Player && s.Schedule.CancelledAt == null)
            .GroupBy(s => s.ParticipantId).Select(g => new { Id = g.Key, Amount = g.Sum(s => (decimal)s.Schedule.Activity.Price) })
            .ToDictionaryAsync(g => g.Id, g => g.Amount, ct);
}
