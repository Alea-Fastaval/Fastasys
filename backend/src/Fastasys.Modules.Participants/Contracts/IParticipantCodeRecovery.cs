using System.Data.Common;

namespace Fastasys.ApiService.Modules.Participants.Contracts;

public sealed record ParticipantCodeRecoveryLease(int ParticipantId, int SubmissionId, string ReleaseVersion, string TokenHash, DateTime ExpiresAt, string ProtectedSnapshot);
public sealed record ParticipantCodeRecoveryTarget(int ParticipantId, int SubmissionId, string ReleaseVersion);
public sealed record ParticipantCodeRecoveryResult(int ParticipantId, string Code);

public interface IParticipantCodeRecovery
{
    Task QueueAsync(int participantId, int submissionId, string releaseVersion, string recipient, string credentialVersion, string tokenHash, string protectedSnapshot, DateTime now, CancellationToken ct);
    Task<ParticipantCodeRecoveryLease?> ClaimAsync(DateTime now, CancellationToken ct);
    Task<bool> IsCurrentAsync(ParticipantCodeRecoveryLease lease, DateTime now, CancellationToken ct);
    Task InvalidateAsync(ParticipantCodeRecoveryLease lease, CancellationToken ct);
    Task<ParticipantCodeRecoveryTarget?> FindAsync(string tokenHash, DateTime now, CancellationToken ct);
    Task<ParticipantCodeRecoveryResult?> RedeemAsync(ParticipantCodeRecoveryTarget target, string tokenHash, DateTime now, DbTransaction transaction, CancellationToken ct);
}
