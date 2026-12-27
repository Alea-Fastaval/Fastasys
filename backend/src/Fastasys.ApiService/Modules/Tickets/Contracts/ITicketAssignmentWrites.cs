namespace Fastasys.ApiService.Modules.Tickets.Contracts;

public interface ITicketAssignmentWrites
{
    // Stage changes in the caller's scoped unit of work. The workflow saves exactly once.
    Task StageReplaceAsync(int participantId, IReadOnlyCollection<int> wantedTypeIds, CancellationToken ct);
    // Confirm against the already-loaded, reviewed entitlement snapshot. Do not silently remove rows
    // inserted after review by re-reading a changed list. The caller must have loaded these rows in the same scope.
    void StageReviewedReplacement(int participantId, IReadOnlyCollection<int> reviewedTypeIds, IReadOnlyCollection<int> wantedTypeIds);
    void StageRemoval(int participantId);
}
