using Fastasys.ApiService.Modules.Payments.Hosted;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Modules.Payments.Public;

public sealed class PublicPaymentLinkOptions
{
    public const string Section = "PublicPaymentLinks";

    // This is a local, isolated development preview, not authorization to collect payments.
    public bool EnableDevelopmentPreview { get; set; }
    public bool EnableDevelopmentSimulation { get; set; }
    public bool IsolatedTestDatabaseConfirmed { get; set; }

    // Enabled only for a separately confirmed, isolated non-production enrollment flow.
    // The hosted capability has a distinct purpose and must never be accepted as a simulation ticket.
    public bool EnableHostedParticipantLinks { get; set; }
    public int HostedLinkLifetimeDays { get; set; } = 365;

    // Optional, ephemeral hosted test demo. Never a real checkout destination or a settlement signal.
    public string? DevelopmentNetsDemoUrl { get; set; }
}

/// <summary>
/// A purpose-bound bearer capability for a confirmed signup. The old preview has a seven-day lifetime; hosted links have a separately bounded lifetime. Never accept a participant
/// number, signup review token or participant password as payment authorization. A changed password, annulment, a
/// superseding confirmation, or removal of the confirmed submission revokes this link.
/// </summary>
public sealed class PublicPaymentLinks(
    IDataProtectionProvider provider,
    TimeProvider clock,
    IOptions<PublicPaymentLinkOptions> options,
    IHostEnvironment environment, IOptions<ParticipantCheckoutOptions>? participantOptions = null
) : IPublicPaymentLinkIssuer
{
    private static readonly TimeSpan PreviewLifetime = TimeSpan.FromDays(7);
    private readonly IDataProtector protector = provider.CreateProtector(
        "Fastasys.Participant.PaymentPreview.v1",
        environment.ApplicationName,
        environment.EnvironmentName
    );

    private readonly IDataProtector hostedProtector = provider.CreateProtector(
        "Fastasys.Participant.PaymentLink.v2",
        environment.ApplicationName,
        environment.EnvironmentName
    );

    private bool IsPreviewEnabled => environment.IsDevelopment() && options.Value.EnableDevelopmentPreview;

    public bool IsHostedEnabled => options.Value.HostedLinkLifetimeDays is >= 1 and <= 730
        && (participantOptions?.Value.Allows(environment) == true
            || (!environment.IsProduction() && options.Value.EnableHostedParticipantLinks && options.Value.IsolatedTestDatabaseConfirmed));

    public bool IsEnabled => IsPreviewEnabled || IsHostedEnabled;

    public bool IsSimulationEnabled =>
        IsPreviewEnabled && !IsHostedEnabled && options.Value.EnableDevelopmentSimulation && options.Value.IsolatedTestDatabaseConfirmed;

    public string? DevelopmentDemoUrl =>
        IsSimulationEnabled
        && Uri.TryCreate(options.Value.DevelopmentNetsDemoUrl, UriKind.Absolute, out var url)
        && url.Scheme == Uri.UriSchemeHttps
        && url.IdnHost == "test.checkout.dibspayment.eu"
        && url.IsDefaultPort
        && url.UserInfo.Length == 0
        && url.Fragment.Length == 0
        && url.AbsolutePath == "/hostedpaymentpage/"
        && url.Query.Length > 1
            ? url.AbsoluteUri
            : null;

    public sealed record Ticket(int ParticipantId, int SubmissionId, string PasswordVersion, DateTimeOffset ExpiresAt, bool Hosted = false);

    // Used only after a successful signup commit. The same relative path can be turned into an absolute link by a
    // future mail dispatcher using the configured public frontend origin, never an incoming Host header.
    public string? Issue(PaymentLinkSubject subject)
    {
        if (
            !IsEnabled
            || subject.ParticipantId <= 0
            || subject.PasswordHash is not { Length: > 0 } hash
            || subject.IsAnnulled
            || subject.CheckedIn
            || !subject.CheckoutEligible
            || subject.SubmissionId <= 0
            || !subject.Confirmed
            || subject.SubmissionParticipantId != subject.ParticipantId
        )
            return null;

        var hosted = IsHostedEnabled;
        var lifetime = hosted ? TimeSpan.FromDays(options.Value.HostedLinkLifetimeDays) : PreviewLifetime;
        var token = (hosted ? hostedProtector : protector).Protect(
            JsonSerializer.Serialize(
                new Ticket(subject.ParticipantId, subject.SubmissionId, PasswordVersion(hash), clock.GetUtcNow() + lifetime, hosted)
            )
        );
        // A fragment stays out of normal web-server logs and referrers. The client posts it in a JSON body.
        return "/payment#token=" + Uri.EscapeDataString(token);
    }

    public Ticket? Read(string? token)
    {
        if (!IsEnabled || token is not { Length: > 0 and <= 1024 }) return null;
        // The new hosted purpose is distinct. An old v1 preview cannot acquire real checkout rights.
        if (IsHostedEnabled && ReadWith(hostedProtector, token, hosted: true) is { } hostedTicket) return hostedTicket;
        return IsPreviewEnabled ? ReadWith(protector, token, hosted: false) : null;
    }

    private Ticket? ReadWith(IDataProtector purpose, string token, bool hosted)
    {
        try
        {
            var ticket = JsonSerializer.Deserialize<Ticket>(purpose.Unprotect(token));
            return ticket is { ParticipantId: > 0, SubmissionId: > 0, PasswordVersion.Length: 64 }
                && ticket.Hosted == hosted && ticket.ExpiresAt > clock.GetUtcNow() ? ticket : null;
        }
        catch (Exception error) when (error is CryptographicException or JsonException or FormatException)
        {
            return null;
        }
    }

    // Callers must obtain the currently eligible participant and submission through ParticipantCheckoutFacts.
    public bool Matches(Ticket ticket, Participant participant, SignupSubmission submission) =>
        ticket.ParticipantId == participant.Id
        && ticket.SubmissionId == submission.Id
        && submission.ParticipantId == participant.Id
        && submission.ConfirmedAt != null
        && !participant.IsAnnulled
        && !ParticipantPasswords.IsLocked(participant, clock.GetUtcNow().UtcDateTime)
        && participant.CheckedInAt == null
        && participant.PasswordHash is { Length: > 0 } hash
        && CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(ticket.PasswordVersion),
            Encoding.UTF8.GetBytes(PasswordVersion(hash))
        );

    private static string PasswordVersion(string passwordHash) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(passwordHash)));
}
