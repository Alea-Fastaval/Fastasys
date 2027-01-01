namespace Fastasys.Modules.Participants.Persistence;

internal sealed class ParticipantCodeRecovery
{
    public int ParticipantId { get; set; }
    public int SubmissionId { get; set; }
    public string ReleaseVersion { get; set; } = string.Empty;
    public string? TokenHash { get; set; }
    public string? CredentialVersion { get; set; }
    public DateTime ExpiresAt { get; set; }
    // A non-null snapshot is queued. A claim clears it before attempting SMTP:
    // ambiguous outcomes never get a second automatic attempt.
    public string? ProtectedSnapshot { get; set; }
}
