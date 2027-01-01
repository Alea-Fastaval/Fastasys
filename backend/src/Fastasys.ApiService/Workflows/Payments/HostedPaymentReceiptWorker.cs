using System.Globalization;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text.Json;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Communications.Contracts;
using Fastasys.ApiService.Modules.Payments.Hosted;
using Fastasys.ApiService.Modules.Signup.Confirmation;
using Fastasys.ApiService.ReadProjections.Payments;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Workflows.Payments;

public sealed record PaymentReceiptSnapshot(int ParticipantId, int SubmissionId, int Amount, string Recipient, string FirstName, string Language);

public sealed class PaymentReceiptCapture(IDataProtectionProvider protection, IOptions<SignupConfirmationMailOptions> options, IHostEnvironment environment)
{
    public bool Enabled => options.Value.AllowsDelivery(environment) && options.Value.HasDeliveryConfiguration;

    public PaymentReceiptMailIntent? Prepare(HostedReconciliationCandidate payment, ParticipantCheckoutView view)
    {
        if (payment.Provider != "ForeningLet") return null;
        if (!Enabled) return options.Value.RecordOutbox ? new(PaymentReceiptMailState.HeldForReview, null) : null;
        if (AuthorizedRecipient(view.Participant, view.Submission) is not { } address)
            return new(PaymentReceiptMailState.ReviewRequired, null, "signupRecipientUnavailable");
        var snapshot = new PaymentReceiptSnapshot(payment.ParticipantId, payment.SubmissionId, payment.Amount, address,
            view.Participant.FirstName, view.Submission.Language == "en" || view.Participant.PreferredLanguage != PreferredLanguage.Danish ? "en" : "da");
        try
        {
            return new(PaymentReceiptMailState.Queued, Protector(protection, payment.PaymentId).Protect(JsonSerializer.Serialize(snapshot)));
        }
        catch (Exception ex) when (ex is CryptographicException or InvalidOperationException)
        {
            // A key-store failure cannot prevent recording a verified monetary settlement.
            return new(PaymentReceiptMailState.ReviewRequired, null, "snapshotUnavailable");
        }
    }

    public static IDataProtector Protector(IDataProtectionProvider provider, int paymentId) =>
        provider.CreateProtector("Fastasys.PaymentReceipt.Snapshot.v1", paymentId.ToString(CultureInfo.InvariantCulture));

    internal static string? AuthorizedRecipient(Participant participant, SignupSubmission submission)
    {
        // Require the exact validated address submitted in the latest confirmed signup and still belonging to the participant.
        // A missing/ambiguous historic form or a staff address edit may need manual review. Never copy the guardian's address.
        var current = participant.Email.Trim();
        if (!MailAddress.TryCreate(current, out var validated) || validated.Address != current) return null;
        try
        {
            using var json = JsonDocument.Parse(submission.Data);
            if (json.RootElement.ValueKind != JsonValueKind.Object) return null;
            var addresses = new HashSet<string>(StringComparer.Ordinal);
            foreach (var page in json.RootElement.EnumerateObject())
            {
                if (page.Value.ValueKind != JsonValueKind.Object) continue;
                foreach (var field in page.Value.EnumerateObject().Where(field => field.NameEquals("email")))
                {
                    if (field.Value.ValueKind != JsonValueKind.String) return null;
                    addresses.Add(field.Value.GetString()!.Trim());
                }
            }
            return addresses.SetEquals([current]) ? current : null;
        }
        catch (JsonException) { return null; }
    }
}

public sealed class HostedPaymentReceiptProcessor(IHostedPaymentReceiptDispatch dispatch, ITemplateMailSender sender,
    PaymentReceiptCapture capture, FastasysDbContext db, IDataProtectionProvider protection, ILogger<HostedPaymentReceiptProcessor> logger)
{
    private const string Template = "payment-confirmation";

    public async Task<bool> ProcessOneAsync(CancellationToken ct)
    {
        if (!capture.Enabled || !sender.IsConfigured || await dispatch.ClaimAsync(ct) is not { } lease) return false;
        try
        {
            PaymentReceiptSnapshot? snapshot;
            try
            {
                snapshot = JsonSerializer.Deserialize<PaymentReceiptSnapshot>(PaymentReceiptCapture.Protector(protection, lease.PaymentId)
                    .Unprotect(lease.ProtectedSnapshot));
            }
            catch (Exception ex) when (ex is CryptographicException or JsonException)
            {
                await dispatch.CompleteAsync(lease, PaymentReceiptMailState.ReviewRequired, "snapshotUnavailable", ct);
                return true;
            }
            if (snapshot is null || snapshot.ParticipantId != lease.ParticipantId || snapshot.SubmissionId != lease.SubmissionId
                || snapshot.Amount != lease.Amount || snapshot.Language is not ("da" or "en"))
            {
                await dispatch.CompleteAsync(lease, PaymentReceiptMailState.ReviewRequired, "snapshotInvalid", ct);
                return true;
            }
            var values = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["firstName"] = snapshot.FirstName,
                // The verified payment amount, never the participant's entire registration quote or provider identifiers.
                ["amount"] = snapshot.Amount.ToString(CultureInfo.InvariantCulture),
            };
            if (!await sender.CanRenderAsync(Template, snapshot.Language, values, ct))
            {
                await dispatch.CompleteAsync(lease, PaymentReceiptMailState.ReviewRequired, "templateNeedsReview", ct);
                return true;
            }
            var participant = await db.Participants.AsNoTracking().SingleOrDefaultAsync(p => p.Id == lease.ParticipantId, ct);
            var submission = await db.SignupSubmissions.AsNoTracking().Where(s => s.ParticipantId == lease.ParticipantId && s.ConfirmedAt != null)
                .OrderByDescending(s => s.ConfirmedAt).ThenByDescending(s => s.Id).FirstOrDefaultAsync(ct);
            var kinds = await db.ParticipantTickets.AsNoTracking().Where(t => t.ParticipantId == lease.ParticipantId)
                .Select(t => t.TicketType.Kind).ToListAsync(ct);
            if (participant is null || participant.IsAnnulled || submission?.Id != lease.SubmissionId
                || PaymentReceiptCapture.AuthorizedRecipient(participant, submission) != snapshot.Recipient
                || !ParticipantCheckoutEligibility.Allows(participant.CategoryId, kinds))
            {
                await dispatch.CompleteAsync(lease, PaymentReceiptMailState.Superseded, "signupOrRecipientChanged", ct);
                return true;
            }
            if (!await dispatch.IsCurrentAsync(lease, ct))
            {
                await dispatch.CompleteAsync(lease, PaymentReceiptMailState.Superseded, "paymentChanged", ct);
                return true;
            }
            var sent = await sender.SendAsync(Template, snapshot.Language, snapshot.Recipient, values, ct);
            await dispatch.CompleteAsync(lease, sent ? PaymentReceiptMailState.Sent : PaymentReceiptMailState.ReviewRequired,
                sent ? null : "deliveryUncertain", ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch
        {
            // Never disclose addresses, message bodies, protected snapshots or provider data in logs.
            logger.LogWarning("Payment receipt delivery requires review");
            await dispatch.CompleteAsync(lease, PaymentReceiptMailState.ReviewRequired, "deliveryUncertain", ct);
        }
        return true;
    }
}

internal sealed class HostedPaymentReceiptWorker(IServiceScopeFactory scopes, IOptions<SignupConfirmationMailOptions> settings,
    IHostEnvironment environment, ILogger<HostedPaymentReceiptWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.Value.AllowsDelivery(environment)) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                if (!await scope.ServiceProvider.GetRequiredService<HostedPaymentReceiptProcessor>().ProcessOneAsync(stoppingToken))
                    await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch { logger.LogWarning("Payment receipt worker will retry its queue check"); await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken); }
        }
    }
}
