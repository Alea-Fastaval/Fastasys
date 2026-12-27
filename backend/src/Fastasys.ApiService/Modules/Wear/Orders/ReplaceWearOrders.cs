using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Wear.Contracts;
using Fastasys.ApiService.Modules.Wear.Domain;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Wear.Orders;

public enum ReplaceWearOutcome { Saved, Invalid, Conflict }
public sealed record ReplaceWearResult(ReplaceWearOutcome Outcome, string? Error = null);

public sealed class ReplaceWearOrders(FastasysDbContext db)
{
    public async Task<ReplaceWearResult> ExecuteAsync(int participantId, UpdateParticipantWearDto dto)
    {
        var posted = dto.Orders ?? [];
        var current = await db.ParticipantWearOrders.Where(o => o.ParticipantId == participantId).ToListAsync();
        var priceIds = posted.Where(o => o.Id == null).Select(o => o.WearPriceId ?? 0).Distinct().ToList();
        var prices = await db
            .WearPrices.AsNoTracking()
            .Where(p => priceIds.Contains(p.Id))
            .Select(p => new { p.Id, p.WearTypeId })
            .ToDictionaryAsync(p => p.Id, p => p.WearTypeId);
        var typeIds = prices.Values.Distinct().ToList();
        var variants = await db
            .WearVariantAttributes.AsNoTracking()
            .Where(v => typeIds.Contains(v.WearTypeId))
            .Select(v => new
            {
                v.WearTypeId,
                v.Variant,
                v.Attribute.Id,
                v.Attribute.Kind,
                v.Attribute.NameDanish,
                v.Attribute.Position,
            })
            .ToListAsync();
        var attributeIds = posted.SelectMany(o => o.AttributeIds ?? []).Distinct().ToList();
        var attributes = await db
            .WearAttributes.AsNoTracking()
            .Where(a => attributeIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, a => new WearRules.Attribute(a.Id, a.Kind, a.NameDanish, a.Position));

        var (isValid, error) = WearOrderRules.Validate(
            posted,
            current.Select(o => o.Id).ToHashSet(),
            prices,
            attributes,
            variants
                .GroupBy(v => v.WearTypeId)
                .ToDictionary(
                    g => g.Key,
                    g =>
                        (IReadOnlyCollection<WearRules.VariantAttribute>)
                            g.Select(v => new WearRules.VariantAttribute(
                                    v.Variant,
                                    new WearRules.Attribute(v.Id, v.Kind, v.NameDanish, v.Position)
                                ))
                                .ToList()
                )
        );
        if (!isValid)
            return new(ReplaceWearOutcome.Invalid, error);

        var kept = posted.Where(o => o.Id != null).ToDictionary(o => o.Id!.Value, o => o.Amount!.Value);
        foreach (var order in current)
        {
            if (kept.TryGetValue(order.Id, out var amount))
                order.Amount = amount;
            else
                db.ParticipantWearOrders.Remove(order);
        }

        foreach (var order in posted.Where(o => o.Id == null))
        {
            var newOrder = new ParticipantWearOrder
            {
                ParticipantId = participantId,
                WearPriceId = order.WearPriceId!.Value,
                Amount = order.Amount!.Value,
            };
            foreach (var attributeId in (order.AttributeIds ?? []).Distinct())
            {
                newOrder.Attributes.Add(new ParticipantWearOrderAttribute { AttributeId = attributeId });
            }

            db.ParticipantWearOrders.Add(newOrder);
        }

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // The wear was changed at the same time, or a price was removed meanwhile
            return new(ReplaceWearOutcome.Conflict, "The wear orders were changed at the same time; try again");
        }

        return new(ReplaceWearOutcome.Saved);
    }
}
