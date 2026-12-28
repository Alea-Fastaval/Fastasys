using System.Text.Json.Serialization;

namespace Fastasys.ApiService.Data.Entities;

public enum SignupConfirmationMailKind
{
    NewSignup,
    UpdatedSignup,
}

// Held historical intents remain non-sendable. Only new explicit dispatch intents may enter Queued.
[JsonConverter(typeof(JsonStringEnumConverter<SignupConfirmationMailState>))]
public enum SignupConfirmationMailState
{
    HeldForReview,
    Queued,
    Sending,
    Sent,
    ReviewRequired,
    Superseded,
}
