using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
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

public sealed record HostedPaymentOutcome(int StatusCode, object? Body = null, string? Reason = null);

public interface IHostedPaymentOperations
{
    bool PilotEnabled();
    int TestParticipantId { get; }
    bool ParticipantCheckoutEnabled();
    Task<HostedPaymentOutcome> PrepareParticipantAsync(int participantId, int submissionId, int expectedAmountPaid, decimal amount, PaymentContact contact, CancellationToken ct);
    Task<HostedPaymentResponse?> ReadPreparedAsync(int participantId, string transactionId, decimal amount, CancellationToken ct);
    Task<HostedPaymentOutcome> CreateAsync(int participantId, decimal amount, PaymentContact? contact, CancellationToken ct);
    Task<HostedPaymentOutcome> GetStatusAsync(string transactionId, CancellationToken ct);
}

internal sealed class HostedPaymentOperations(PaymentsDbContext db, IHostedPaymentProvider provider,
    IOptions<OnlinePaymentPilotOptions> settings, IOptions<ParticipantCheckoutOptions> participantSettings, IHostEnvironment environment, TimeProvider clock, IDataProtectionProvider protection, ILogger<HostedPaymentOperations> logger) : IHostedPaymentOperations
{
    public int TestParticipantId => settings.Value.TestParticipantId;

    public async Task<HostedPaymentOutcome> CreateAsync(int participantId, decimal amount, PaymentContact? contact, CancellationToken ct)
    {
        if (!PilotEnabled()) return Unavailable();
        if (participantId != TestParticipantId) return new(404);
        if (amount <= 0 || amount > 10000000 || decimal.Truncate(amount) != amount)
            return new(409, new { reason = "unsupportedBalance" }, "unsupportedBalance");
        // The default pilot still exports no participant data. The contact flag requires an isolated account.
        contact = settings.Value.UseParticipantContact ? contact?.Validated() : null;
        if (settings.Value.UseParticipantContact && contact is null)
            return new(409, new { reason = "invalidPaymentContact" }, "invalidPaymentContact");

        return await TimedPrepare(participantId, amount, contact, ct);
    }

    public bool ParticipantCheckoutEnabled() => participantSettings.Value.Allows(environment)
        && participantSettings.Value.ActiveProvider == provider.Key && provider.IsConfigured;

    public async Task<HostedPaymentOutcome> PrepareParticipantAsync(int participantId, int submissionId, int expectedAmountPaid, decimal amount, PaymentContact contact, CancellationToken ct)
    {
        if (!ParticipantCheckoutEnabled()) return new(503, new { reason = "participantCheckoutUnavailable" }, "participantCheckoutUnavailable");
        if (amount <= 0 || amount > 10000000 || decimal.Truncate(amount) != amount)
            return new(409, new { reason = "unsupportedBalance" }, "unsupportedBalance");
        if (contact.Validated() is not { } validated)
            return new(409, new { reason = "invalidPaymentContact" }, "invalidPaymentContact");
        return await TimedPrepare(participantId, amount, validated, ct, submissionId, expectedAmountPaid);
    }

    public async Task<HostedPaymentResponse?> ReadPreparedAsync(int participantId, string transactionId, decimal amount, CancellationToken ct)
    {
        if (!ParticipantCheckoutEnabled()) return null;
        var payment = await db.Payments.AsNoTracking().SingleOrDefaultAsync(p => p.TransactionId == transactionId
            && p.ParticipantId == participantId && p.Amount == amount && p.Status == PaymentStatus.Pending
            && p.PaymentProvider == provider.Key && p.ProviderAccountReference == provider.AccountReference
            && p.ReconciliationReviewReason == null, ct);
        if (payment?.CheckoutStage != CheckoutPreparationStage.InvoiceKnown || payment.ProviderInvoiceId is null
            || payment.ProtectedCheckoutUrl is null || payment.CheckoutVerifiedAt is not DateTime verified
            || verified < clock.GetUtcNow().UtcDateTime.AddMinutes(-5)) return null;
        try
        {
            var url = CheckoutProtector(payment).Unprotect(payment.ProtectedCheckoutUrl);
            return provider.IsAllowedCheckoutUrl(url) ? new(payment.TransactionId, payment.Status.ToString(), amount, url) : null;
        }
        catch (CryptographicException) { return null; }
    }

    private async Task<HostedPaymentOutcome> TimedPrepare(int participantId, decimal amount, PaymentContact? contact, CancellationToken ct, int? submissionId = null, int? expectedAmountPaid = null)
    {
        var started = Stopwatch.GetTimestamp();
        try { return await Prepare(participantId, amount, contact, ct, submissionId, expectedAmountPaid); }
        finally { logger.LogInformation("Hosted checkout preparation took {ElapsedMs} ms", Stopwatch.GetElapsedTime(started).TotalMilliseconds); }
    }

    private async Task<HostedPaymentOutcome> Prepare(int participantId, decimal amount, PaymentContact? contact, CancellationToken ct, int? submissionId, int? expectedAmountPaid)
    {
        // Any still-pending attempt blocks a new attempt, including another provider or account.
        var pending = await db.Payments.Where(p => p.ParticipantId == participantId && p.Status == PaymentStatus.Pending).ToListAsync(ct);
        if (pending.Count > 1) return Review(pending[0], "multiplePendingPayments");
        var payment = pending.SingleOrDefault();
        if (payment is not null)
        {
            if (payment.PaymentProvider != provider.Key) return Review(payment, "providerChanged");
            if (payment.ProviderAccountReference != provider.AccountReference) return Review(payment, "providerAccountChanged");
            if (payment.Amount != amount) return Review(payment, "balanceChanged");
            if (payment.SignupSubmissionId != submissionId || payment.ExpectedAmountPaid != expectedAmountPaid)
                return Review(payment, "signupOrBalanceChanged");
            if (payment.ReconciliationReviewReason != null)
                return Review(payment, "paymentHistoryReviewRequired");
            if (payment.ProviderMemberId is not null && payment.ProviderInvoiceId is not null)
            {
                try
                {
                    if (await Evidence(payment, ct) != PaymentEvidence.AwaitingPayment)
                        return Review(payment, "paymentHistoryReviewRequired");
                    return await RememberCheckout(payment, await provider.GetInvoiceAsync(payment.ProviderInvoiceId, payment.TransactionId, ct), ct);
                }
                catch (HostedPaymentProviderException) { return Review(payment, "providerVerificationUnavailable"); }
            }

            // Only our explicit pre-POST states may be resumed. A legacy incomplete
            // attempt or a state recorded before a possibly completed POST is ambiguous.
            if (payment.CheckoutStage is not (CheckoutPreparationStage.Reserved or CheckoutPreparationStage.MemberKnown))
                return Review(payment, "providerCreationUncertain");
        }
        else
        {
            // Reuse a verified debtor only within the same provider account and participant.
            var members = await db.Payments.Where(p => p.ParticipantId == participantId && p.PaymentProvider == provider.Key
                    && p.ProviderAccountReference == provider.AccountReference && p.ProviderMemberId != null)
                .Select(p => p.ProviderMemberId!).Distinct().Take(2).ToListAsync(ct);
            if (members.Count > 1) return new(409, new { reason = "providerMemberReviewRequired" }, "providerMemberReviewRequired");
            payment = new Payment
            {
                ParticipantId = participantId,
                Amount = amount,
                Currency = "DKK",
                TransactionId = $"FS-{Guid.NewGuid():N}",
                Status = PaymentStatus.Pending,
                PaymentProvider = provider.Key,
                ProviderAccountReference = provider.AccountReference,
                ProviderMemberId = members.SingleOrDefault(),
                CheckoutStage = members.Count == 1 ? CheckoutPreparationStage.MemberKnown : CheckoutPreparationStage.Reserved,
                SignupSubmissionId = submissionId,
                ExpectedAmountPaid = expectedAmountPaid,
                ReconcileAfter = submissionId is not null ? clock.GetUtcNow().UtcDateTime.AddMinutes(2) : null,
                CreatedAt = clock.GetUtcNow().UtcDateTime
            };
            db.Payments.Add(payment);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                return new(409, new { reason = "paymentAlreadyPending" }, "paymentAlreadyPending");
            }
        }

        try
        {
            if (payment.CheckoutStage == CheckoutPreparationStage.Reserved)
            {
                // Commit each non-idempotent request's intent before sending it. A concurrent
                // request cannot win the same stage transition, and a crash never blindly retries.
                payment.CheckoutStage = CheckoutPreparationStage.MemberCreating;
                await db.SaveChangesAsync(ct);
                payment.ProviderMemberId = await provider.CreateMemberAsync(participantId, payment.TransactionId, contact, ct);
                payment.CheckoutStage = CheckoutPreparationStage.MemberKnown;
                await db.SaveChangesAsync(ct);
            }
            else if (contact is not null && payment.ProviderMemberId is not null)
            {
                // Known debtor; PUT of the same four fields is idempotent and preserves activity assignments.
                await provider.UpdateMemberContactAsync(payment.ProviderMemberId, contact, ct);
            }

            if (payment.ProviderMemberId is null || payment.CheckoutStage != CheckoutPreparationStage.MemberKnown)
                return Review(payment, "providerCreationUncertain");
            payment.CheckoutStage = CheckoutPreparationStage.InvoiceCreating;
            await db.SaveChangesAsync(ct);

            var checkout = await provider.CreateInvoiceAsync(payment.ProviderMemberId, amount, payment.TransactionId, ct);
            payment.ProviderInvoiceId = checkout.InvoiceId;
            payment.CheckoutStage = CheckoutPreparationStage.InvoiceKnown;
            // Keep the known invoice before protecting or responding with its URL; a later GET can recover it.
            await db.SaveChangesAsync(ct);
            return await RememberCheckout(payment, checkout, ct);
        }
        catch (DbUpdateConcurrencyException) { return Review(payment, "paymentAlreadyPending"); }
        catch (HostedPaymentProviderException) { return Review(payment, "providerCreationUncertain"); }
    }

    public async Task<HostedPaymentOutcome> GetStatusAsync(string transactionId, CancellationToken ct)
    {
        if (!PilotEnabled()) return Unavailable();
        var payment = await db.Payments.AsNoTracking().SingleOrDefaultAsync(p =>
            p.TransactionId == transactionId
            && p.ParticipantId == settings.Value.TestParticipantId, ct);
        if (payment is null) return new(404);
        if (payment.PaymentProvider != provider.Key) return Review(payment, "providerChanged");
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
            && config.TestParticipantId > 0 && config.ActiveProvider == provider.Key && provider.IsConfigured;
    }

    private static HostedPaymentOutcome Unavailable() => new(503, new { reason = "paymentPilotUnavailable" });

    private async Task<HostedPaymentOutcome> RememberCheckout(Payment payment, HostedCheckout checkout, CancellationToken ct)
    {
        if (checkout.InvoiceId != payment.ProviderInvoiceId || checkout.Amount != payment.Amount)
            return Review(payment, "invoiceMismatch");
        if (checkout.Url is not { Length: > 0 and <= 2048 } url || !provider.IsAllowedCheckoutUrl(url))
        {
            // The invoice is known but its current checkout is not usable. Never return an older URL.
            payment.ProtectedCheckoutUrl = null;
            payment.CheckoutVerifiedAt = null;
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { return Review(payment, "paymentAlreadyPending"); }
            return Review(payment, "checkoutUnavailable");
        }

        // Persist only protected URL data; no secret is included in audit, logs or host read projections.
        payment.ProtectedCheckoutUrl = CheckoutProtector(payment).Protect(url);
        payment.CheckoutVerifiedAt = clock.GetUtcNow().UtcDateTime;
        payment.CheckoutStage = CheckoutPreparationStage.InvoiceKnown;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Review(payment, "paymentAlreadyPending"); }
        return new(200, new HostedPaymentResponse(payment.TransactionId, payment.Status.ToString(), payment.Amount, url));
    }

    private IDataProtector CheckoutProtector(Payment payment) =>
        protection.CreateProtector("Fastasys.HostedCheckout.v1", payment.PaymentProvider, payment.ProviderAccountReference!, payment.TransactionId);

    private Task<PaymentEvidence> Evidence(Payment payment, CancellationToken ct) =>
        payment.ProviderMemberId is not null && payment.ProviderInvoiceId is not null
            ? provider.ReadEvidenceAsync(payment.ProviderMemberId, payment.ProviderInvoiceId, payment.Amount, payment.CreatedAt, ct)
            : Task.FromResult(PaymentEvidence.ManualReviewRequired);

    private HostedPaymentOutcome Review(Payment payment, string reason) =>
        new(409, new { reason, transactionId = payment.TransactionId, status = payment.Status.ToString() }, reason);
}
