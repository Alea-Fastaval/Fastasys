namespace Fastasys.Modules.Participants.Persistence;

internal sealed class ParticipantSignupAccess
{
    public int ParticipantId { get; set; }
    public string ReleaseVersion { get; set; } = string.Empty;
    public string CredentialVersion { get; set; } = string.Empty;
    public string? TokenHash { get; set; }
    public string? ProtectedToken { get; set; }
    public DateTime? RevokedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
}
