using System.Text.Json;
using System.Security.Cryptography;
using Fastasys.ApiService.Contracts;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Signup.Contracts;
using Fastasys.ApiService.Modules.Signup.Public;
using Fastasys.ApiService.ReadProjections.Signup;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Modules.Signup.Confirmation;

public sealed record SignupConfirmationSnapshot(int ParticipantId, string Recipient, string Summary,
    int EventYear, DateOnly? ChangeDeadline, decimal Total, int Paid);

public sealed class SignupConfirmationCapture(SignupRegistrationSummary summary, IDataProtectionProvider protection,
    IOptions<SignupConfirmationMailOptions> options, IHostEnvironment environment)
{
    public bool Enabled => options.Value.AllowsDelivery(environment) && options.Value.HasDeliveryConfiguration;

    public async Task<SignupConfirmationMailIntentData> ProtectAsync(SignupConfirmationMailIntentData intent,
        Participant participant, SignupStatusDto status, SignupSubmitResultDto result, CancellationToken ct)
    {
        var snapshot = new SignupConfirmationSnapshot(participant.Id, participant.Email.Trim(),
            await summary.ReadAsync(participant, intent.Language, ct),
            status.ConventionStart?.Year ?? intent.RecordedAt.Year, status.ConventionEnd ?? status.SignupEnd, result.Total, result.Paid);
        string protectedSnapshot;
        try
        {
            protectedSnapshot = Protector(protection, intent.SignupSubmissionId).Protect(JsonSerializer.Serialize(snapshot));
        }
        catch (CryptographicException)
        {
            // Do not lose a successfully evaluated registration if the key store is unavailable.
            // No recipient or message has been persisted; this requires a manual review.
            intent.State = SignupConfirmationMailState.ReviewRequired;
            return intent;
        }
        return new QueuedSignupConfirmationMailIntentData
        {
            SignupSubmissionId = intent.SignupSubmissionId,
            TemplateKey = intent.TemplateKey,
            Language = intent.Language,
            Kind = intent.Kind,
            RecordedAt = intent.RecordedAt,
            State = SignupConfirmationMailState.Queued,
            ProtectedSnapshot = protectedSnapshot,
        };
    }

    public static IDataProtector Protector(IDataProtectionProvider provider, int submissionId) =>
        provider.CreateProtector("Fastasys.SignupConfirmation.Snapshot.v1", submissionId.ToString(System.Globalization.CultureInfo.InvariantCulture));
}
