using Fastasys.ApiService.Modules.Signup.Contracts;
using Fastasys.ApiService.Data.Entities;

namespace Fastasys.ApiService.Contracts;

/// <summary>
/// A durable, non-sendable record of the email that might follow a confirmed signup.
/// No destination address, body, submitted signup, password, or token is copied here.
/// </summary>
public class SignupConfirmationMailIntentData
{
    // One automatic confirmation intent per successfully committed signup submission.
    public int SignupSubmissionId { get; set; }
    public required string TemplateKey { get; set; }
    public required string Language { get; set; }
    public SignupConfirmationMailKind Kind { get; set; }
    public DateTime RecordedAt { get; set; }
    public SignupConfirmationMailState State { get; set; } = SignupConfirmationMailState.HeldForReview;
}


// New, explicitly enabled delivery only. The actual destination and registration
// summary are encrypted; historical held rows keep their original metadata.
public sealed class QueuedSignupConfirmationMailIntentData : SignupConfirmationMailIntentData
{
    public required string ProtectedSnapshot { get; set; }
}
