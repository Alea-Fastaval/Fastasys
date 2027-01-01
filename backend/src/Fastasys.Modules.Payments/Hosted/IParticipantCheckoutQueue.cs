using System.Data.Common;

namespace Fastasys.ApiService.Modules.Payments.Contracts;

public enum ParticipantCheckoutState { Queued, Processing, Ready, ReviewRequired, Settled, Unavailable }
public sealed record ParticipantCheckoutJob(int SubmissionId, int ParticipantId, ParticipantCheckoutState State,
    DateTime UpdatedAt, string? TransactionId, decimal? Amount, string? Reason);
public sealed record CheckoutJobLease(int SubmissionId, int ParticipantId, Guid LeaseId);

public interface IParticipantCheckoutQueue
{
    bool Enabled { get; }
    Task EnqueueAsync(int participantId, int submissionId, DbTransaction? transaction, CancellationToken ct);
    Task<ParticipantCheckoutJob?> ReadAsync(int participantId, int submissionId, CancellationToken ct);
    Task<CheckoutJobLease?> ClaimAsync(CancellationToken ct);
    Task<IAsyncDisposable?> TryAcquirePreparationAsync(CheckoutJobLease lease, CancellationToken ct);
    Task<string?> WithdrawalBlockAsync(int participantId, int submissionId, CancellationToken ct);
    Task<string?> StopForWithdrawalAsync(int participantId, int submissionId, DbTransaction transaction, CancellationToken ct);
    Task CompleteAsync(CheckoutJobLease lease, ParticipantCheckoutState state, string? transactionId, decimal? amount, string? reason, CancellationToken ct);
    Task RequeueAsync(int participantId, int submissionId, CancellationToken ct);
}
