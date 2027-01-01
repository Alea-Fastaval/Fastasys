using System.Data.Common;

namespace Fastasys.ApiService.Modules.Wear.Contracts;

public interface IWearSignupWrites
{
    // The participant row is locked by confirmation. Refuse rather than wait on staff order/price locks.
    Task<bool> LockForReviewAsync(int? participantId, int[] selectedWearTypeIds, DbTransaction transaction, CancellationToken ct);
    // Stage edits against the reviewed rows in the caller's transaction; no independent commit.
    Task WriteReviewedOrdersAsync(int participantId, IReadOnlyCollection<int> reviewedIds, IReadOnlyList<PlannedWearOrder> wanted, DbTransaction? transaction, CancellationToken ct);
    Task RemoveAsync(int participantId, DbTransaction? transaction, CancellationToken ct);
}
