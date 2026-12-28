using System.Data.Common;
using Fastasys.ApiService.Modules.Wear.Contracts;
using Fastasys.Modules.Wear.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Wear.Orders;

internal record ReviewedWearRow(int Id, int WearPriceId, int Amount, int[] Attributes);
internal record ReviewedWearChanges(int[] Removed, PlannedWearOrder[] Added)
{
    internal static ReviewedWearChanges Plan(IEnumerable<ReviewedWearRow> current, IReadOnlyList<PlannedWearOrder> wanted)
    {
        var unmatched = current.OrderBy(row => row.Id).ToList();
        var added = new List<PlannedWearOrder>();
        foreach (var planned in wanted)
        {
            var same = unmatched.FirstOrDefault(row => row.WearPriceId == planned.WearPriceId && row.Amount == planned.Amount
                && row.Attributes.Order().SequenceEqual(planned.AttributeIds.Distinct().Order()));
            if (same is not null) unmatched.Remove(same);
            else added.Add(planned);
        }
        return new(unmatched.Select(row => row.Id).ToArray(), added.ToArray());
    }
}

internal sealed class WearSignupWrites : IWearSignupWrites
{
    public async Task WriteReviewedOrdersAsync(int participantId, IReadOnlyCollection<int> reviewedIds, IReadOnlyList<PlannedWearOrder> wanted, DbTransaction? transaction, CancellationToken ct)
    {
        if (transaction is null) throw new InvalidOperationException("Reviewed wear writes require the shared signup transaction.");
        await using var shared = await ModuleDbContexts.EnlistPostgresAsync<WearDbContext>(transaction, options => new(options), ct);
        var reviewed = reviewedIds.ToHashSet();
        var current = await shared.ParticipantWearOrders.Include(row => row.Attributes)
            .Where(row => row.ParticipantId == participantId && reviewed.Contains(row.Id)).ToListAsync(ct);
        if (current.Count != reviewed.Count) throw new DbUpdateConcurrencyException("Reviewed wear rows changed before confirmation.");
        var plan = ReviewedWearChanges.Plan(current.Select(row => new ReviewedWearRow(row.Id, row.WearPriceId, row.Amount, row.Attributes.Select(a => a.AttributeId).ToArray())), wanted);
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
