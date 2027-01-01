using System.Data.Common;

namespace Fastasys.ApiService.Modules.Tickets.Contracts;

public interface ITicketAssignmentWrites
{
    // The relational caller owns the transaction and commit. Only reviewed rows may be removed.
    Task ReplaceReviewedAsync(int participantId, IReadOnlyCollection<int> reviewedTypeIds, IReadOnlyCollection<int> wantedTypeIds, DbTransaction? transaction, CancellationToken ct);
    Task RemoveAsync(int participantId, DbTransaction? transaction, CancellationToken ct);
}

public sealed class JuniorAdmissionChangeException() : InvalidOperationException("Junior admission must use the signup or waitlist workflow.");

public interface ITicketAssignmentEditor
{
    Task ReplaceAsync(int participantId, IReadOnlyCollection<int> wantedTypeIds, CancellationToken ct);
}
