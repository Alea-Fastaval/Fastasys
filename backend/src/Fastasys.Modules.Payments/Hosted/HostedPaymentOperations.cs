using Fastasys.ApiService.Data.Entities;
using Fastasys.Modules.Payments.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Npgsql;
using Payment = Fastasys.Modules.Payments.Persistence.Payment;

namespace Fastasys.ApiService.Modules.Payments.Hosted;

public record CreatePaymentRequestDto(int ParticipantId);
public record HostedPaymentResponse(string TransactionId, string Status, decimal Amount, string CheckoutUrl);
public record PaymentStatusResponse(string TransactionId, string Status, decimal Amount, string Evidence, bool PostedToBalance);

public sealed record HostedPaymentOutcome(int StatusCode, object? Body = null);

public interface IHostedPaymentOperations
{
    bool PilotEnabled();
    int TestParticipantId { get; }
    Task<HostedPaymentOutcome> CreateAsync(int participantId, decimal amount, CancellationToken ct);
    Task<HostedPaymentOutcome> GetStatusAsync(string transactionId, CancellationToken ct);
}

internal sealed class HostedPaymentOperations(PaymentsDbContext db, IHostedPaymentProvider provider,
    IOptions<OnlinePaymentPilotOptions> settings, IHostEnvironment environment, TimeProvider clock) : IHostedPaymentOperations
{
    public int TestParticipantId => settings.Value.TestParticipantId;

    public async Task<HostedPaymentOutcome> CreateAsync(int participantId, decimal amount, CancellationToken ct)
    {
        if (!PilotEnabled()) return Unavailable();
        if (participantId != TestParticipantId) return new(404);
        if (amount <= 0 || amount > 10000000 || decimal.Truncate(amount) != amount)
            return new(409, new { reason = "unsupportedBalance" });
        var existing = await db.Payments.SingleOrDefaultAsync(p =>
            p.ParticipantId == participantId && p.PaymentProvider == provider.Key && p.Status == PaymentStatus.Pending, ct);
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
            ParticipantId = participantId,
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
            return new(409, new { reason = "paymentAlreadyPending" });
        }

        try
        {
            payment.ProviderMemberId = await provider.CreateMemberAsync(participantId, payment.TransactionId, ct);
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

    public async Task<HostedPaymentOutcome> GetStatusAsync(string transactionId, CancellationToken ct)
    {
        if (!PilotEnabled()) return Unavailable();
        var payment = await db.Payments.AsNoTracking().SingleOrDefaultAsync(p =>
            p.TransactionId == transactionId
            && p.ParticipantId == settings.Value.TestParticipantId
            && p.PaymentProvider == provider.Key, ct);
        if (payment is null) return new(404);
        if (payment.ProviderAccountReference != provider.AccountReference) return Review(payment, "providerAccountChanged");

        try
        {
            var evidence = await Evidence(payment, ct);
            // Payment history is evidence for manual reconciliation. It never writes the balance.
            return new(200, new PaymentStatusResponse(
                payment.TransactionId, payment.Status.ToString(), payment.Amount, evidence.ToString(), PostedToBalance: false
            ));
        }
        catch (HostedPaymentProviderException)
        {
            return Review(payment, "providerVerificationUnavailable");
        }
    }

    public bool PilotEnabled()
    {
        var config = settings.Value;
        return !environment.IsProduction() && config.Enabled && config.IsolatedTestAccountConfirmed
            && config.TestParticipantId > 0 && provider.IsConfigured;
    }

    private static HostedPaymentOutcome Unavailable() => new(503, new { reason = "paymentPilotUnavailable" });

    private HostedPaymentOutcome Checkout(Payment payment, HostedCheckout checkout)
    {
        if (checkout.InvoiceId != payment.ProviderInvoiceId || checkout.Amount != payment.Amount)
            return Review(payment, "invoiceMismatch");

        return new(200, new HostedPaymentResponse(payment.TransactionId, payment.Status.ToString(), payment.Amount, checkout.Url));
    }

    private Task<PaymentEvidence> Evidence(Payment payment, CancellationToken ct) =>
        payment.ProviderMemberId is not null && payment.ProviderInvoiceId is not null
            ? provider.ReadEvidenceAsync(payment.ProviderMemberId, payment.ProviderInvoiceId, payment.Amount, payment.CreatedAt, ct)
            : Task.FromResult(PaymentEvidence.ManualReviewRequired);

    private HostedPaymentOutcome Review(Payment payment, string reason) =>
        new(409, new { reason, transactionId = payment.TransactionId, status = payment.Status.ToString() });
}
