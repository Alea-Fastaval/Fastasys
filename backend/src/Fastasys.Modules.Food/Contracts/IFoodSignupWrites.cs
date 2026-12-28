using System.Data.Common;

namespace Fastasys.ApiService.Modules.Food.Contracts;

public readonly record struct FoodOrderKey(int FoodTypeId, DateTime Date);

public interface IFoodSignupWrites
{
    // Stage only the already-loaded reviewed orders; the signup workflow owns its commit.
    Task WriteReviewedOrdersAsync(int participantId, IReadOnlyCollection<FoodOrderKey> reviewed, IReadOnlyCollection<FoodOrderKey> wanted, DbTransaction? transaction, CancellationToken ct);
}
