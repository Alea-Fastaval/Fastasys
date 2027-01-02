using System.Globalization;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text.Json;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Communications.Contracts;
using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Payments.Public;
using Fastasys.ApiService.Modules.Signup.Confirmation;
using Fastasys.ApiService.Modules.Signup.Contracts;
using Fastasys.ApiService.ReadProjections.Payments;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Workflows.Signup;

public sealed class SignupConfirmationProcessor(ISignupConfirmationDispatch dispatch, ITemplateMailSender sender,
    PublicPaymentLinks links, IParticipantCheckoutQueue queue, ParticipantCheckoutFacts paymentFacts, FastasysDbContext db,
    IDataProtectionProvider protection, IOptions<SignupConfirmationMailOptions> options, IHostEnvironment environment,
    ILogger<SignupConfirmationProcessor> logger, SignupParticipantAccess? signupAccess = null)
{
    public async Task<bool> ProcessOneAsync(CancellationToken ct)
    {
        var config = options.Value;
        if (!config.AllowsDelivery(environment) || !config.HasDeliveryConfiguration || !sender.IsConfigured) return false;
        var lease = await dispatch.ClaimAsync(ct);
        if (lease is null) return false;

        try
        {
            SignupConfirmationSnapshot? snapshot;
            try
            {
                snapshot = JsonSerializer.Deserialize<SignupConfirmationSnapshot>(
                    SignupConfirmationCapture.Protector(protection, lease.SubmissionId).Unprotect(lease.ProtectedSnapshot));
            }
            catch (Exception ex) when (ex is CryptographicException or JsonException)
            {
                await dispatch.CompleteAsync(lease, SignupConfirmationMailState.ReviewRequired, "snapshotUnavailable", ct);
                return true;
            }
            if (snapshot is null || !MailAddress.TryCreate(snapshot.Recipient, out var address) || address.Address != snapshot.Recipient)
            {
                await dispatch.CompleteAsync(lease, SignupConfirmationMailState.ReviewRequired, "invalidRecipient", ct);
                return true;
            }
            var participant = await db.Participants.AsNoTracking().SingleOrDefaultAsync(p => p.Id == snapshot.ParticipantId, ct);
            var submission = await db.SignupSubmissions.AsNoTracking()
                .Where(s => s.ParticipantId == snapshot.ParticipantId && s.ConfirmedAt != null)
                .OrderByDescending(s => s.ConfirmedAt).ThenByDescending(s => s.Id).FirstOrDefaultAsync(ct);
            // Never send a historical event to a replacement address, superseded signup or changed admission status.
            if (participant is null || participant.IsAnnulled
                || !string.Equals(participant.Email.Trim(), snapshot.Recipient, StringComparison.Ordinal)
                || submission?.Id != lease.SubmissionId)
            {
                await dispatch.CompleteAsync(lease, SignupConfirmationMailState.Superseded, "signupOrRecipientChanged", ct);
                return true;
            }
            var kinds = await db.ParticipantTickets.AsNoTracking().Where(t => t.ParticipantId == snapshot.ParticipantId)
                .Select(t => t.TicketType.Kind).ToListAsync(ct);
            var admissionTemplate = SignupConfirmationMail.TemplateFor(participant.CategoryId, kinds);
            var expectedTemplate = lease.TemplateKey == SignupConfirmationMail.JuniorOfferTemplate
                ? SignupConfirmationMail.JuniorTemplate : lease.TemplateKey;
            if (admissionTemplate != expectedTemplate)
            {
                await dispatch.CompleteAsync(lease, SignupConfirmationMailState.Superseded, "admissionStatusChanged", ct);
                return true;
            }

            var content = new SignupConfirmationContent(lease.Language);
            List<string> details = [];
            if (lease.TemplateKey != SignupConfirmationMail.ReserveTemplate)
            {
                // Payment details can already have changed independently of the confirmed registration details.
                var view = await paymentFacts.ReadAsync(participant.Id, submission.Id, ct);
                if (admissionTemplate == SignupConfirmationMail.JuniorTemplate && view is null)
                {
                    await dispatch.CompleteAsync(lease, SignupConfirmationMailState.ReviewRequired, "checkoutEligibilityChanged", ct);
                    return true;
                }
                var total = view?.Summary.Total ?? snapshot.Total;
                var paid = view?.Summary.Paid ?? snapshot.Paid;
                var remaining = Math.Max(0, total - paid);
                details = content.PaymentDetails(total, paid);
                if (remaining > 0 && view is not null && queue.Enabled && links.IsHostedEnabled)
                {
                    // A stable Fastasys capability is usable even before the provider has produced its invoice.
                    // This is a safe recovery for a confirmed signup whose queue wasn't available initially.
                    await queue.EnqueueAsync(participant.Id, submission.Id, null, ct);
                    if (links.Issue(new PaymentLinkSubject(participant.Id, submission.Id, submission.ParticipantId,
                            participant.PasswordHash, true, participant.IsAnnulled, participant.CheckedInAt != null, true)) is { } path)
                        details.Add(content.Text("Betal din tilmelding", "Pay for your signup") + ": "
                            + new Uri(SignupConfirmationMailOptions.Origin(config.PublicBaseUrl)!, path).AbsoluteUri);
                    else details.Add(content.Text("Kontakt Fastaval om betaling.", "Contact Fastaval about payment."));
                }
                else if (remaining > 0)
                    details.Add(content.Text("Kontakt Fastaval om betaling.", "Contact Fastaval about payment."));
                else details.Add(content.Text("Der er intet restbeløb.", "There is no outstanding balance."));
            }

            var registrationUrl = config.RegistrationUrl!;
            if (signupAccess is not null && await signupAccess.IssueAsync(participant.Id,
                    ParticipantCodeRecoverySecurity.Version(participant), ct, submission.Id) is { } accessPath)
                registrationUrl = new Uri(SignupConfirmationMailOptions.Origin(config.PublicBaseUrl)!, accessPath).AbsoluteUri;
            // After cutoff or unavailable access issuance, retain the ordinary public registration URL.
            // Revalidate the canonical revision again before any external transport attempt.
            if (!await db.Participants.AsNoTracking().AnyAsync(p => p.Id == snapshot.ParticipantId && !p.IsAnnulled
                    && p.Email == participant.Email && p.PasswordHash == participant.PasswordHash, ct)
                || await db.SignupSubmissions.AsNoTracking().Where(s => s.ParticipantId == snapshot.ParticipantId && s.ConfirmedAt != null)
                    .OrderByDescending(s => s.ConfirmedAt).ThenByDescending(s => s.Id).Select(s => (int?)s.Id).FirstOrDefaultAsync(ct) != submission.Id)
            {
                await dispatch.CompleteAsync(lease, SignupConfirmationMailState.Superseded, "signupOrRecipientChanged", ct);
                return true;
            }
            var values = content.TemplateValues(lease.TemplateKey, snapshot.EventYear, participant.Id.ToString(CultureInfo.InvariantCulture),
                participant.FirstName, snapshot.Summary, details, registrationUrl, snapshot.ChangeDeadline, config.ContactEmail!);
            if (!await sender.CanRenderAsync(lease.TemplateKey, lease.Language, values, ct))
            {
                await dispatch.CompleteAsync(lease, SignupConfirmationMailState.ReviewRequired, "templateNeedsReview", ct);
                return true;
            }
            var sent = await sender.SendAsync(lease.TemplateKey, lease.Language, snapshot.Recipient, values, ct);
            // SMTP may have accepted the message even if the client lost the response. A failed
            // send is review-only; a second automatic attempt could deliver two confirmations.
            await dispatch.CompleteAsync(lease, sent ? SignupConfirmationMailState.Sent : SignupConfirmationMailState.ReviewRequired,
                sent ? null : "deliveryUncertain", ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw; // Sending lease expires into manual review, not another automatic SMTP message.
        }
        catch
        {
            // Never log recipient, rendered message, bearer URL, provider or SMTP exception data.
            logger.LogWarning("Signup confirmation delivery needs review");
            await dispatch.CompleteAsync(lease, SignupConfirmationMailState.ReviewRequired, "deliveryUncertain", ct);
        }
        return true;
    }
}

internal sealed class SignupConfirmationWorker(IServiceScopeFactory scopes, IOptions<SignupConfirmationMailOptions> options,
    IHostEnvironment environment, ILogger<SignupConfirmationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.AllowsDelivery(environment)) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                if (!await scope.ServiceProvider.GetRequiredService<SignupConfirmationProcessor>().ProcessOneAsync(stoppingToken))
                    await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch
            {
                logger.LogWarning("Signup confirmation worker will retry its queue check");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }
}
