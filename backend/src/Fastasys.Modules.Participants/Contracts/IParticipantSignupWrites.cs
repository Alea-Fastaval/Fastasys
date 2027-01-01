namespace Fastasys.ApiService.Modules.Participants.Contracts;

public enum ParticipantSignupAuthentication { Verified, Locked, Wrong }
public sealed record ParticipantSignupIdentity(ParticipantSignupAuthentication Outcome, int? ParticipantId = null)
{
    public string? CredentialVersion { get; init; }
}

public interface IParticipantSignupWrites
{
    Task<ParticipantSignupIdentity> VerifyIdAsync(int? id, string? password, DateTime now, CancellationToken ct);
    Task<ParticipantSignupIdentity> VerifyIdentifierAsync(string identifier, string? password, DateTime now, CancellationToken ct);
}
