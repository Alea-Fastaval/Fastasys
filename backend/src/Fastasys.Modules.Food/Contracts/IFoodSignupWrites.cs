using System.Data.Common;

namespace Fastasys.ApiService.Modules.Food.Contracts;

public readonly record struct FoodOrderKey(int FoodTypeId, DateTime Date);

public interface IFoodSignupWrites
{
    // Lock selected and existing catalogue rows before the participant row, following the staff food lock order.
    Task<IReadOnlyCollection<FoodOrderKey>?> LockForReviewAsync(int? participantId, int[] typeIds, int[] servingIds, DbTransaction transaction, CancellationToken ct);
    Task<bool> ReviewOrdersStillLockedAsync(int participantId, IReadOnlyCollection<FoodOrderKey> locked, DbTransaction transaction, CancellationToken ct);

    // Stage only the already-loaded reviewed orders; the signup workflow owns its commit.
    Task WriteReviewedOrdersAsync(int participantId, IReadOnlyCollection<FoodOrderKey> reviewed, IReadOnlyCollection<FoodOrderKey> wanted, DbTransaction? transaction, CancellationToken ct);
}
