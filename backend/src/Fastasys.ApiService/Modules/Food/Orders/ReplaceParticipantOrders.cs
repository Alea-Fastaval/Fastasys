using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Food.Domain;
using Fastasys.ApiService.Modules.Food.Persistence;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Food.Orders;

public enum ParticipantOrderOutcome { Saved, Missing, Invalid, Allocated, Conflict }
public record ParticipantOrderResult(ParticipantOrderOutcome Outcome, string? Message = null);

public sealed class ReplaceParticipantOrders(FastasysDbContext db, IParticipantEligibility participants)
{
    public async Task<ParticipantOrderResult> ExecuteAsync(int participantId, IReadOnlyList<ParticipantFoodOrderFieldsDto>? posted, CancellationToken ct)
    {
        if (!await participants.ExistsAsync(participantId, ct))
            return new(ParticipantOrderOutcome.Missing, "Participant not found");

        posted ??= [];

        // Main's food endpoints lock the serving of an order while they change it, and so do handouts and marketplace
        // offers. Locking the servings of every order this touches keeps a handout from coming in between the check and
        // the save.
        var keys = await db
            .ParticipantFoods.AsNoTracking()
            .Where(o => o.ParticipantId == participantId)
            .Select(o => new { o.FoodTypeId, o.Date })
            .ToListAsync(ct);
        var dates = keys.Select(k => DateOnly.FromDateTime(k.Date))
            .Concat(posted.Where(o => o.Date != null).Select(o => o.Date!.Value))
            .Distinct()
            .ToArray();
        var typeIds = keys.Select(k => k.FoodTypeId)
            .Concat(posted.Where(o => o.FoodTypeId != null).Select(o => o.FoodTypeId!.Value))
            .Distinct()
            .ToArray();
        var servingIds = await db
            .FoodServings.Where(s => dates.Contains(s.Date) && s.FoodTypes.Any(t => typeIds.Contains(t.Id)))
            .Select(s => s.Id)
            .ToArrayAsync(ct);
        await using var transaction = await FoodOrders.LockServings(db, servingIds, ct);

        var current = await db.ParticipantFoods.Where(o => o.ParticipantId == participantId).ToListAsync(ct);
        var allocated = await db
            .ParticipantFoods.Where(o => o.ParticipantId == participantId)
            .Select(o => new
            {
                o.FoodTypeId,
                o.Date,
                Allocated = o.Handouts.Count(h => h.UndoneAt == null) + o.Offers.Count(f => f.ClosedAt == null),
            })
            .ToDictionaryAsync(o => (o.FoodTypeId, o.Date), o => o.Allocated, ct);
        var currentOrders = current.ToDictionary(
            o => (o.FoodTypeId, DateOnly.FromDateTime(o.Date)),
            o => new FoodOrderRules.CurrentOrder(o.Quantity, allocated.GetValueOrDefault((o.FoodTypeId, o.Date)))
        );
        var choices = (
            await db
                .FoodServings.AsNoTracking()
                .SelectMany(s => s.FoodTypes.Where(t => t.IsActive), (s, t) => new { t.Id, s.Date })
                .ToListAsync(ct)
        )
            .Select(c => (c.Id, c.Date))
            .ToHashSet();

        var (isValid, error) = FoodOrderRules.Validate(posted, currentOrders, choices);
        if (!isValid)
            return new(ParticipantOrderOutcome.Invalid, error);

        var (isAvailable, allocatedError) = FoodOrderRules.CheckAllocated(posted, currentOrders);
        if (!isAvailable)
            return new(ParticipantOrderOutcome.Allocated, allocatedError);

        var wanted = posted.ToDictionary(o => (o.FoodTypeId!.Value, o.Date!.Value), o => o.Quantity!.Value);
        foreach (var order in current)
        {
            order.Quantity = wanted.GetValueOrDefault((order.FoodTypeId, DateOnly.FromDateTime(order.Date)));
        }

        foreach (var ((foodTypeId, date), quantity) in wanted.Where(w => !currentOrders.ContainsKey(w.Key)))
        {
            db.ParticipantFoods.Add(
                new ParticipantFood
                {
                    ParticipantId = participantId,
                    FoodTypeId = foodTypeId,
                    Date = FoodDates.OrderDate(date),
                    Quantity = quantity,
                }
            );
        }

        try
        {
            await db.SaveChangesAsync(ct);
            if (transaction is not null)
                await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The food was changed at the same time, or a dish was removed meanwhile
            return new(ParticipantOrderOutcome.Conflict, "The food orders were changed at the same time; try again");
        }

        return new(ParticipantOrderOutcome.Saved);
    }
}
