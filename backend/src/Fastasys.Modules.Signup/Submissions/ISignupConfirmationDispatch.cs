using System.Data.Common;
using Fastasys.ApiService.Data.Entities;

namespace Fastasys.ApiService.Modules.Signup.Contracts;

public sealed record SignupMailLease(int SubmissionId, Guid LeaseId, string TemplateKey, string Language, string ProtectedSnapshot);
public sealed record SignupMailDispatchStatus(SignupConfirmationMailState State, int Attempts, DateTime? DeliveredAt, string? Reason);
public interface ISignupConfirmationDispatch
{
    Task<SignupMailDispatchStatus?> ReadStatusAsync(int submissionId, CancellationToken ct);
    Task<SignupMailLease?> ClaimAsync(CancellationToken ct);
    Task CompleteAsync(SignupMailLease lease, SignupConfirmationMailState state, string? reason, CancellationToken ct);
    Task<bool> ResendAsync(int submissionId, bool acknowledgeUncertainDelivery, CancellationToken ct);
    Task<bool> SuppressUnsentOfferAsync(int submissionId, DbTransaction transaction, CancellationToken ct);
}
