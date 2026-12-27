namespace Fastasys.ApiService.Modules.Participants.Contracts;

public enum ParticipantSignupAuthentication { Verified, Locked, Wrong }
public sealed record ParticipantSignupIdentity(ParticipantSignupAuthentication Outcome, int? ParticipantId = null);

public interface IParticipantSignupWrites
{
    Task<ParticipantSignupIdentity> VerifyIdAsync(int? id, string? password, DateTime now, CancellationToken ct);
    Task<ParticipantSignupIdentity> VerifyIdentifierAsync(string identifier, string? password, DateTime now, CancellationToken ct);
    void StageConfirmedMetadata(int participantId, DateTime nowUtc, decimal originalPrice, bool gdprAccepted, int? knowsFastavalFrom);
}
