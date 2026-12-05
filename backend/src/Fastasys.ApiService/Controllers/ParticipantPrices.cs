using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Controllers;

// The Pris breakdown box of the participant page (see ParticipantPriceDto): what the participant has, priced with
// PriceRules
internal static class ParticipantPrices
{
    public static async Task<ParticipantPriceDto> LoadAsync(InfosysDbContext db, Participant p)
    {
        var tickets = await db.ParticipantTickets
            .AsNoTracking()
            .Where(t => t.ParticipantId == p.Id)
            .Select(t => new PriceRules.TicketRow(t.TicketType.Kind, t.TicketType.Price))
            .ToListAsync();

        var food = await db.ParticipantFoods
            .AsNoTracking()
            .Where(o => o.ParticipantId == p.Id)
            .Select(o => new PriceRules.FoodOrder(o.Date, o.FoodTypeId, o.FoodType.Price, o.FoodType.MealPeriod, o.Quantity))
            .ToListAsync();

        var wear = await db.ParticipantWearOrders
            .AsNoTracking()
            .Where(o => o.ParticipantId == p.Id)
            .Select(o => new PriceRules.WearOrder(o.WearPrice.Price, o.Amount))
            .ToListAsync();

        // Infosys has no cancelled schedules. Wishes and spots on a cancelled schedule cost nothing (the user,
        // 2026-12-05).

        // calcActivities(true): the signup wishes (deltagere_tilmeldinger)
        var signups = await db.ScheduleSignups
            .AsNoTracking()
            .Where(s => s.ParticipantId == p.Id && s.Schedule.CancelledAt == null)
            .Select(s => new PriceRules.ActivityRow(s.Role == RunSeatRole.Player, s.Schedule.Activity.Price))
            .ToListAsync();

        // calcActivities(false): the spots of the Aktiviteter box (Deltagere::getPladser), with a designer's automatic
        // spots
        var spots = (await ParticipantSpots.LoadAsync(db, p)).Where(s => !s.IsCancelled).ToList();
        var activityIds = spots.Select(s => s.ActivityId).Distinct().ToList();
        var activityPrices = await db.Activities
            .AsNoTracking()
            .Where(a => activityIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, a => a.Price);
        var assigned = spots
            .Select(s => new PriceRules.ActivityRow(s.Role == ParticipantActivityRole.Player, activityPrices[s.ActivityId]))
            .ToList();

        return new ParticipantPriceDto(
            // TODO when the signup is ported (step 9): its stored total (see ParticipantPriceDto)
            OriginalPrice: null,
            Entry: PriceRules.Entry(tickets),
            Food: PriceRules.Food(food, p.FinancialSupport),
            Wear: PriceRules.Wear(wear),
            SignedUpActivities: PriceRules.Activities(signups),
            AssignedActivities: PriceRules.Activities(assigned),
            Other: PriceRules.Other(tickets),
            Alea: PriceRules.Alea(tickets));
    }
}
