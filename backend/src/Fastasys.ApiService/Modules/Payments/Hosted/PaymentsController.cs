using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.ApiService.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Fastasys.ApiService.Modules.Payments.Hosted;

public record CreatePaymentRequestDto(int ParticipantId);
public record HostedPaymentResponse(string TransactionId, string Status, decimal Amount, string CheckoutUrl);
public record PaymentStatusResponse(string TransactionId, string Status, decimal Amount, string Evidence, bool PostedToBalance);

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = RequireActiveAdminFilter.Role)]
[TypeFilter(typeof(RequireActiveAdminFilter))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[AuditChanges]
public sealed class PaymentsController(
    FastasysDbContext db,
    IHostedPaymentProvider provider,
    IPaymentPriceFacts priceFacts,
    IOptions<OnlinePaymentPilotOptions> settings,
    IHostEnvironment environment,
    TimeProvider clock
) : ControllerBase
{
    [HttpPost("create")]
    [ProducesResponseType<HostedPaymentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> CreatePayment(CreatePaymentRequestDto request, CancellationToken ct)
    {
        if (!PilotEnabled()) return Unavailable();
        // This is a staff-only pilot for one synthetic registration in an isolated test association.
        // It must not be used by the public signup client yet.
        if (request.ParticipantId != settings.Value.TestParticipantId) return NotFound();

        var participant = await db.Participants.SingleOrDefaultAsync(p => p.Id == request.ParticipantId, ct);
        if (participant is null) return NotFound();
        if (participant.IsAnnulled || participant.CheckedInAt.HasValue)
            return Conflict(new { reason = "participantNotEligible" });

        // Use the canonical server-side signup price, not a client-supplied price, original quote,
        // or amount from a return URL. The current participant balance accepts whole DKK.
        var price = await priceFacts.ReadAsync(participant.Id, participant.OriginalPrice ?? 0, participant.FinancialSupport,
            participant.OrganizerAreaId, participant.GameActivityId, ct);
        var amount = price.SignupTotal - participant.AmountPaid;
        if (amount <= 0 || amount > 10000000 || decimal.Truncate(amount) != amount)
            return Conflict(new { reason = "unsupportedBalance" });

        var existing = await db.Payments.SingleOrDefaultAsync(p =>
            p.ParticipantId == participant.Id && p.PaymentProvider == provider.Key && p.Status == PaymentStatus.Pending, ct);
        if (existing is not null)
        {
            if (existing.ProviderAccountReference != provider.AccountReference) return Review(existing, "providerAccountChanged");
            if (existing.Amount != amount) return Review(existing, "balanceChanged");
            if (existing.ProviderMemberId is null || existing.ProviderInvoiceId is null)
                return Review(existing, "providerCreationUncertain");
            try
            {
                var evidence = await Evidence(existing, ct);
                if (evidence != PaymentEvidence.AwaitingPayment) return Review(existing, "paymentHistoryReviewRequired");
                return Checkout(existing, await provider.GetInvoiceAsync(existing.ProviderInvoiceId, existing.TransactionId, ct));
            }
            catch (HostedPaymentProviderException)
            {
                return Review(existing, "providerVerificationUnavailable");
            }
        }

        // Save a durable local reservation before the first external POST. A provider might process
        // a request even when its response is lost. No retry may silently create another invoice.
        var payment = new Payment
        {
            ParticipantId = participant.Id,
            Amount = amount,
            Currency = "DKK",
            TransactionId = $"FS-{Guid.NewGuid():N}",
            Status = PaymentStatus.Pending,
            PaymentProvider = provider.Key,
            ProviderAccountReference = provider.AccountReference,
            CreatedAt = clock.GetUtcNow().UtcDateTime
        };
        db.Payments.Add(payment);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Conflict(new { reason = "paymentAlreadyPending" });
        }

        try
        {
            payment.ProviderMemberId = await provider.CreateMemberAsync(participant.Id, payment.TransactionId, ct);
            await db.SaveChangesAsync(ct);

            var checkout = await provider.CreateInvoiceAsync(payment.ProviderMemberId, amount, payment.TransactionId, ct);
            payment.ProviderInvoiceId = checkout.InvoiceId;
            await db.SaveChangesAsync(ct);
            return Checkout(payment, checkout);
        }
        catch (HostedPaymentProviderException)
        {
            // Keep the reservation. An administrator must inspect the provider by local reference
            // rather than create another invoice when a write may already have succeeded.
            return Review(payment, "providerCreationUncertain");
        }
    }

    [HttpGet("{transactionId}/status")]
    [ProducesResponseType<PaymentStatusResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> GetStatus(string transactionId, CancellationToken ct)
    {
        if (!PilotEnabled()) return Unavailable();
        var payment = await db.Payments.AsNoTracking().SingleOrDefaultAsync(p =>
            p.TransactionId == transactionId
            && p.ParticipantId == settings.Value.TestParticipantId
            && p.PaymentProvider == provider.Key, ct);
        if (payment is null) return NotFound();
        if (payment.ProviderAccountReference != provider.AccountReference) return Review(payment, "providerAccountChanged");

        try
        {
            var evidence = await Evidence(payment, ct);
            // Payment history is evidence for manual reconciliation. It never writes the balance.
            return Ok(new PaymentStatusResponse(
                payment.TransactionId, payment.Status.ToString(), payment.Amount, evidence.ToString(), PostedToBalance: false
            ));
        }
        catch (HostedPaymentProviderException)
        {
            return Review(payment, "providerVerificationUnavailable");
        }
    }

    private bool PilotEnabled()
    {
        var config = settings.Value;
        return !environment.IsProduction() && config.Enabled && config.IsolatedTestAccountConfirmed
            && config.TestParticipantId > 0 && provider.IsConfigured;
    }

    private IActionResult Unavailable() =>
        StatusCode(StatusCodes.Status503ServiceUnavailable, new { reason = "paymentPilotUnavailable" });

    private IActionResult Checkout(Payment payment, HostedCheckout checkout)
    {
        if (checkout.InvoiceId != payment.ProviderInvoiceId || checkout.Amount != payment.Amount)
            return Review(payment, "invoiceMismatch");

        return Ok(new HostedPaymentResponse(payment.TransactionId, payment.Status.ToString(), payment.Amount, checkout.Url));
    }

    private Task<PaymentEvidence> Evidence(Payment payment, CancellationToken ct) =>
        payment.ProviderMemberId is not null && payment.ProviderInvoiceId is not null
            ? provider.ReadEvidenceAsync(payment.ProviderMemberId, payment.ProviderInvoiceId, payment.Amount, payment.CreatedAt, ct)
            : Task.FromResult(PaymentEvidence.ManualReviewRequired);

    private IActionResult Review(Payment payment, string reason) =>
        Conflict(new { reason, transactionId = payment.TransactionId, status = payment.Status.ToString() });
}
