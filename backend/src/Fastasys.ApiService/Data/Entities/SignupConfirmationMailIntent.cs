namespace Fastasys.ApiService.Data.Entities;

/// <summary>
/// A durable, non-sendable record of the email that might follow a confirmed signup.
/// No destination address, body, submitted signup, password, or token is copied here.
/// </summary>
public sealed class SignupConfirmationMailIntent
{
    // One automatic confirmation intent per successfully committed signup submission.
    public int SignupSubmissionId { get; set; }
    public SignupSubmission SignupSubmission { get; set; } = null!;
    public required string TemplateKey { get; set; }
    public required string Language { get; set; }
    public SignupConfirmationMailKind Kind { get; set; }
    public DateTime RecordedAt { get; set; }
    public SignupConfirmationMailState State { get; set; } = SignupConfirmationMailState.HeldForReview;
}

public enum SignupConfirmationMailKind
{
    NewSignup,
    UpdatedSignup,
}

// Intents from this release are not queued for delivery. A future dispatch integration needs a separate activation.
public enum SignupConfirmationMailState
{
    HeldForReview,
}
