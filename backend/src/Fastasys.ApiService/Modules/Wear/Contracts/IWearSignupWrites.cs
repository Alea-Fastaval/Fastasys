namespace Fastasys.ApiService.Modules.Wear.Contracts;

public interface IWearSignupWrites
{
    // Stage edits against the reviewed rows in the caller's transaction; no independent commit.
    void StageReviewedOrders(int participantId, IReadOnlyCollection<int> reviewedIds, IReadOnlyList<PlannedWearOrder> wanted);
    void StageRemoval(int participantId);
}
