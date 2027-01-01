using System.Data.Common;
using Fastasys.ApiService.Modules.Wear.Contracts;
using Fastasys.Modules.Wear.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Wear.Orders;

internal record ReviewedWearRow(int Id, int WearPriceId, int Amount, int[] Attributes, bool IsReceived);
internal record ReviewedWearChanges(int[] Removed, PlannedWearOrder[] Added)
{
    internal static ReviewedWearChanges Plan(IEnumerable<ReviewedWearRow> current, IReadOnlyList<PlannedWearOrder> wanted)
    {
        var unmatched = current.OrderBy(row => row.Id).ToList();
        var added = new List<PlannedWearOrder>();
        foreach (var planned in wanted)
        {
            var same = unmatched.FirstOrDefault(row => row.IsReceived == planned.IssuedOrderId.HasValue
                && (!row.IsReceived || row.Id == planned.IssuedOrderId)
                && row.WearPriceId == planned.WearPriceId && row.Amount == planned.Amount
                && row.Attributes.Order().SequenceEqual(planned.AttributeIds.Distinct().Order()));
            if (same is not null) unmatched.Remove(same);
            else if (planned.IssuedOrderId.HasValue) throw new DbUpdateConcurrencyException("An issued wear order changed before confirmation.");
            else added.Add(planned);
        }
        if (unmatched.Any(row => row.IsReceived)) throw new DbUpdateConcurrencyException("An issued wear order cannot be replaced in signup.");
        return new(unmatched.Select(row => row.Id).ToArray(), added.ToArray());
    }
}

internal sealed class WearSignupWrites : IWearSignupWrites
{
    public async Task<bool> LockForReviewAsync(int? participantId, int[] selectedWearTypeIds, DbTransaction transaction, CancellationToken ct)
    {
        await using var shared = await ModuleDbContexts.EnlistPostgresAsync<WearDbContext>(transaction, options => new(options), ct);
        return await LockReviewAsync(shared, participantId, selectedWearTypeIds, ct);
    }

    private static async Task<bool> LockReviewAsync(WearDbContext db, int? participantId, int[] selectedWearTypeIds, CancellationToken ct)
    {
        var ownTypes = Array.Empty<int>();
        if (participantId is { } id)
        {
            // A staff replacement may hold an order row while waiting for the participant FK. Never
            // wait on that inverse lock order; decline the stale review. The participant lock prevents inserts.
            var expected = await db.ParticipantWearOrders.AsNoTracking().Where(row => row.ParticipantId == id)
                .Select(row => row.Id).ToArrayAsync(ct);
            var locked = await db.Database.SqlQuery<int>($"""SELECT "Id" AS "Value" FROM participant_wear_orders WHERE "ParticipantId" = {id} ORDER BY "Id" FOR UPDATE SKIP LOCKED""").ToListAsync(ct);
            if (!expected.ToHashSet().SetEquals(locked)) return false;
            ownTypes = await db.ParticipantWearOrders.AsNoTracking().Where(row => row.ParticipantId == id)
                .Select(row => row.WearPrice.WearTypeId).Distinct().ToArrayAsync(ct);
        }
        var types = ownTypes.Concat(selectedWearTypeIds).Distinct().Order().ToArray();
        if (types.Length == 0) return true;
        // Shared catalogue locks allow unrelated participants to buy the same popular product.
        // Staff catalogue update/delete take the exclusive type lock before any price or variant change,
        // including adding a previously missing category price. Lock all existing category rows too.
        // A category switch may select a price that has never been ordered before.
        var lockedTypes = await db.Database.SqlQuery<int>($"""SELECT "Id" AS "Value" FROM wear_types WHERE "Id" = ANY({types}) ORDER BY "Id" FOR SHARE SKIP LOCKED""").ToListAsync(ct);
        if (!types.ToHashSet().SetEquals(lockedTypes)) return false;
        var prices = await db.WearPrices.AsNoTracking().Where(price => types.Contains(price.WearTypeId)).Select(price => price.Id).ToArrayAsync(ct);
        var lockedPrices = await db.Database.SqlQuery<int>($"""SELECT "Id" AS "Value" FROM wear_prices WHERE "WearTypeId" = ANY({types}) ORDER BY "Id" FOR SHARE SKIP LOCKED""").ToListAsync(ct);
        if (!prices.ToHashSet().SetEquals(lockedPrices)) return false;
        var variantCount = await db.WearVariantAttributes.AsNoTracking().CountAsync(variant => types.Contains(variant.WearTypeId), ct);
        var lockedVariants = await db.Database.SqlQuery<int>($"""SELECT 1 AS "Value" FROM wear_variant_attributes WHERE "WearTypeId" = ANY({types}) ORDER BY "WearTypeId", "Variant", "AttributeId" FOR SHARE SKIP LOCKED""").ToListAsync(ct);
        return variantCount == lockedVariants.Count;
    }

    public async Task WriteReviewedOrdersAsync(int participantId, IReadOnlyCollection<int> reviewedIds, IReadOnlyList<PlannedWearOrder> wanted, DbTransaction? transaction, CancellationToken ct)
    {
        if (transaction is null) throw new InvalidOperationException("Reviewed wear writes require the shared signup transaction.");
        await using var shared = await ModuleDbContexts.EnlistPostgresAsync<WearDbContext>(transaction, options => new(options), ct);
        var priceIds = wanted.Select(order => order.WearPriceId).Distinct().ToArray();
        var prices = await shared.WearPrices.AsNoTracking().Where(price => priceIds.Contains(price.Id))
            .Select(price => new { price.Id, price.WearTypeId }).ToArrayAsync(ct);
        if (prices.Length != priceIds.Length || !await LockReviewAsync(shared, participantId, prices.Select(price => price.WearTypeId).Distinct().ToArray(), ct))
            throw new DbUpdateConcurrencyException("Wear rows changed before confirmation.");
        var reviewed = reviewedIds.ToHashSet();
        var current = await shared.ParticipantWearOrders.Include(row => row.Attributes)
            .Where(row => row.ParticipantId == participantId).ToListAsync(ct);
        if (!reviewed.SetEquals(current.Select(row => row.Id))) throw new DbUpdateConcurrencyException("Reviewed wear rows changed before confirmation.");
        var plan = ReviewedWearChanges.Plan(current.Select(row => new ReviewedWearRow(row.Id, row.WearPriceId, row.Amount, row.Attributes.Select(a => a.AttributeId).ToArray(), row.IsReceived)), wanted);
        shared.ParticipantWearOrders.RemoveRange(current.Where(row => plan.Removed.Contains(row.Id)));
        foreach (var planned in plan.Added)
        {
            var order = new ParticipantWearOrder { ParticipantId = participantId, WearPriceId = planned.WearPriceId, Amount = planned.Amount };
            foreach (var attributeId in planned.AttributeIds.Distinct()) order.Attributes.Add(new ParticipantWearOrderAttribute { AttributeId = attributeId });
            shared.ParticipantWearOrders.Add(order);
        }
        await shared.SaveChangesAsync(ct);
    }

    public async Task RemoveAsync(int participantId, DbTransaction? transaction, CancellationToken ct)
    {
        if (transaction is null) throw new InvalidOperationException("Wear removal requires the shared participant deletion transaction.");
        await using var shared = await ModuleDbContexts.EnlistPostgresAsync<WearDbContext>(transaction, options => new(options), ct);
        await shared.ParticipantWearOrders.Where(row => row.ParticipantId == participantId).ExecuteDeleteAsync(ct);
    }
}
