using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Wear.Contracts;

namespace Fastasys.ApiService.Modules.Wear.Orders;

internal sealed class WearSignupWrites(FastasysDbContext db) : IWearSignupWrites
{
    // The previous system removeAllWear. An order with the same price, amount and attributes as one in the signup is kept as it is.
    public void StageReviewedOrders(int participantId, IReadOnlyCollection<int> reviewedIds, IReadOnlyList<PlannedWearOrder> wanted)
    {
        var unmatched = db.ParticipantWearOrders.Local.Where(order => order.ParticipantId == participantId && reviewedIds.Contains(order.Id)).OrderBy(order => order.Id).ToList();
        if (unmatched.Count != reviewedIds.Distinct().Count()) throw new InvalidOperationException("Reviewed wear rows must be loaded in the caller's scope.");
        var added = new List<PlannedWearOrder>();
        foreach (var planned in wanted)
        {
            var same = unmatched.FirstOrDefault(order =>
                order.WearPriceId == planned.WearPriceId
                && order.Amount == planned.Amount
                && order
                    .Attributes.Select(attribute => attribute.AttributeId)
                    .Order()
                    .SequenceEqual(planned.AttributeIds.Distinct().Order())
            );
            if (same != null)
            {
                unmatched.Remove(same);
            }
            else
            {
                added.Add(planned);
            }
        }

        foreach (var order in unmatched)
        {
            db.ParticipantWearOrders.Remove(order);
        }
        foreach (var planned in added)
        {
            var order = new ParticipantWearOrder
            {
                ParticipantId = participantId,
                WearPriceId = planned.WearPriceId,
                Amount = planned.Amount,
            };
            foreach (var attributeId in planned.AttributeIds.Distinct())
            {
                order.Attributes.Add(new ParticipantWearOrderAttribute { AttributeId = attributeId });
            }
            db.ParticipantWearOrders.Add(order);
        }
    }

    public void StageRemoval(int participantId) =>
        db.ParticipantWearOrders.RemoveRange(db.ParticipantWearOrders.Where(o => o.ParticipantId == participantId));
}
