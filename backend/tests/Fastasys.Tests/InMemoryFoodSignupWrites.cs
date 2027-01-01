using System.Data.Common;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Food.Orders;

namespace Fastasys.Tests;

internal sealed class InMemoryFoodSignupWrites(FastasysDbContext db) : IFoodSignupWrites
{
    public Task<IReadOnlyCollection<FoodOrderKey>?> LockForReviewAsync(int? participantId, int[] typeIds, int[] servingIds,
        DbTransaction transaction, CancellationToken ct) => Task.FromResult<IReadOnlyCollection<FoodOrderKey>?>([]);
    public Task<bool> ReviewOrdersStillLockedAsync(int participantId, IReadOnlyCollection<FoodOrderKey> locked,
        DbTransaction transaction, CancellationToken ct) => Task.FromResult(true);

    public Task WriteReviewedOrdersAsync(int participantId, IReadOnlyCollection<FoodOrderKey> reviewed, IReadOnlyCollection<FoodOrderKey> wanted, DbTransaction? transaction, CancellationToken ct)
    {
        var previous = reviewed.ToHashSet();
        var current = db.ParticipantFoods.Local.Where(o => o.ParticipantId == participantId && previous.Contains(new(o.FoodTypeId, o.Date))).ToList();
        if (current.Count != previous.Count) throw new InvalidOperationException("Reviewed food rows must be loaded in the caller's scope.");
        var plan = ReviewedFoodChanges.Plan(current.Select(o => (new FoodOrderKey(o.FoodTypeId, o.Date), o.FoodType?.IsActive != false)), wanted);
        db.ParticipantFoods.RemoveRange(current.Where(o => plan.Removed.Contains(new FoodOrderKey(o.FoodTypeId, o.Date))));
        db.ParticipantFoods.AddRange(plan.Added.Select(key => new ParticipantFood { ParticipantId = participantId, FoodTypeId = key.FoodTypeId, Date = key.Date, Quantity = 1 }));
        return Task.CompletedTask;
    }
}
