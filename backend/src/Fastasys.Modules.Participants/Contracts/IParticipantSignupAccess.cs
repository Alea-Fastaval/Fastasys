using System.Data.Common;

namespace Fastasys.ApiService.Modules.Participants.Contracts;

public sealed record ParticipantSignupAccessData(int ParticipantId, string ReleaseVersion, string CredentialVersion,
    string TokenHash, string ProtectedToken, DateTime ExpiresAt);

public interface IParticipantSignupAccess
{
    Task<ParticipantSignupAccessData?> GetOrCreateAsync(ParticipantSignupAccessData candidate, DateTime now, bool replace,
        DbTransaction? transaction, CancellationToken ct, bool allowReissue = true);
    Task<ParticipantSignupAccessData?> FindAsync(string tokenHash, DateTime now, DbTransaction? transaction, CancellationToken ct);
    Task<bool> IsCurrentAsync(int participantId, string tokenHash, string credentialVersion, string releaseVersion,
        DateTime now, DbTransaction? transaction, CancellationToken ct);
    Task<bool> RevokeAsync(int participantId, CancellationToken ct, int? actorId = null, DateTime? now = null);
}
