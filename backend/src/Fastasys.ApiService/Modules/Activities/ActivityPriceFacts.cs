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

    public async Task<IReadOnlyDictionary<int, decimal>> ReadActiveWishesAsync(CancellationToken ct) =>
        await db.ScheduleSignups.AsNoTracking()
            .Where(s => !s.Participant.IsAnnulled && s.Role == RunSeatRole.Player && s.Schedule.CancelledAt == null)
            .GroupBy(s => s.ParticipantId).Select(g => new { Id = g.Key, Amount = g.Sum(s => (decimal)s.Schedule.Activity.Price) })
            .ToDictionaryAsync(g => g.Id, g => g.Amount, ct);
}
