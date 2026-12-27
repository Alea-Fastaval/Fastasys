using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Food.Contracts;

namespace Fastasys.ApiService.Modules.Food.Orders;

internal sealed class FoodSignupWrites(FastasysDbContext db) : IFoodSignupWrites
{
    public void StageReviewedOrders(int participantId, IReadOnlyCollection<FoodOrderKey> reviewed, IReadOnlyCollection<FoodOrderKey> wanted)
    {
        var previous = reviewed.ToHashSet();
        var current = db.ParticipantFoods.Local.Where(o => o.ParticipantId == participantId && previous.Contains(new(o.FoodTypeId, o.Date))).ToList();
        if (current.Count != previous.Count) throw new InvalidOperationException("Reviewed food rows must be loaded in the caller's scope.");
        var requested = wanted.ToHashSet();
        foreach (var order in current.Where(o => o.FoodType?.IsActive != false && !requested.Contains(new(o.FoodTypeId, o.Date))))
            db.ParticipantFoods.Remove(order);
        foreach (var key in requested.Where(key => !previous.Contains(key)).OrderBy(key => key.Date))
            db.ParticipantFoods.Add(new ParticipantFood { ParticipantId = participantId, FoodTypeId = key.FoodTypeId, Date = key.Date, Quantity = 1 });
    }
}
