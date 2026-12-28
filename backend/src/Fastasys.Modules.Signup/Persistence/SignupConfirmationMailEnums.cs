namespace Fastasys.ApiService.Data.Entities;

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
