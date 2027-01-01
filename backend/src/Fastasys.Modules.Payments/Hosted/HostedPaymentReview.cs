using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.Modules.Payments.Persistence;
using Fastasys.Modules.Payments.Hosted;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Payments.Hosted;

public sealed record HostedPaymentReviewRow(int Id, string TransactionId, string Provider, string? Account,
    string? MemberId, string? InvoiceId, decimal Amount, string Status, string? ReviewReason,
    DateTime CreatedAt, DateTime? CompletedAt, bool CanRelease, DateTime? ManuallyClosedAt,
    int? ManuallyClosedBy, string? ManualClosureReason, string? ReceiptMailState, DateTime? ReceiptMailUpdatedAt, string? ReceiptMailReason);

public interface IHostedPaymentReview
{
    Task<IReadOnlyList<HostedPaymentReviewRow>> ListAsync(int participantId, CancellationToken ct);
    Task<bool> ReleaseExternallyClosedAsync(int participantId, int paymentId, string invoiceId, int actor, string reason, CancellationToken ct);
}

internal sealed class HostedPaymentReview(PaymentsDbContext db, TimeProvider clock) : IHostedPaymentReview
{
    public async Task<IReadOnlyList<HostedPaymentReviewRow>> ListAsync(int participantId, CancellationToken ct)
        => await db.Payments.AsNoTracking().Where(p => p.ParticipantId == participantId && p.ProviderAccountReference != null)
            .OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id)
            .Select(p => new HostedPaymentReviewRow(p.Id, p.TransactionId, p.PaymentProvider, p.ProviderAccountReference,
                p.ProviderMemberId, p.ProviderInvoiceId, p.Amount, p.Status.ToString(), p.ReconciliationReviewReason,
                p.CreatedAt, p.CompletedAt, p.Status == PaymentStatus.Pending && p.CheckoutStage == CheckoutPreparationStage.InvoiceKnown
                    && p.ProviderInvoiceId != null, p.ManuallyClosedAt, p.ManuallyClosedBy, p.ManualClosureReason,
                p.ReceiptMailState.HasValue ? p.ReceiptMailState.Value.ToString() : null, p.ReceiptMailUpdatedAt, p.ReceiptMailReason)).ToListAsync(ct);

    public async Task<bool> ReleaseExternallyClosedAsync(int participantId, int paymentId, string invoiceId, int actor,
        string reason, CancellationToken ct)
    {
        if (actor <= 0 || string.IsNullOrWhiteSpace(reason) || reason.Length > 500 || string.IsNullOrWhiteSpace(invoiceId)) return false;
        // The authorized operator has independently checked that the specific old invoice
        // is unpaid and permanently non-payable. This endpoint never performs a provider
        // cancellation or refund, and cannot release an unknown or in-flight provider write.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Never clear a lease while the worker is preparing this participant's external invoice.
        if (!await ParticipantCheckoutFence.TryTransactionAsync(db, participantId, ct)) return false;
        var now = clock.GetUtcNow().UtcDateTime;
        var count = await db.Payments.Where(p => p.Id == paymentId && p.ParticipantId == participantId
                && p.Status == PaymentStatus.Pending && p.CheckoutStage == CheckoutPreparationStage.InvoiceKnown
                && p.ProviderAccountReference != null && p.ProviderInvoiceId == invoiceId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.Status, PaymentStatus.Cancelled)
                .SetProperty(p => p.ManuallyClosedAt, now).SetProperty(p => p.ManuallyClosedBy, actor)
                .SetProperty(p => p.ManualClosureReason, reason).SetProperty(p => p.ReconcileAfter, (DateTime?)null)
                .SetProperty(p => p.ProtectedCheckoutUrl, (string?)null).SetProperty(p => p.CheckoutVerifiedAt, (DateTime?)null), ct);
        if (count != 1) return false;
        // No new invoice is created by the staff action. A subsequent visit to the
        // existing provider-independent Fastasys link requeues the current signup.
        await db.CheckoutJobs.Where(j => j.ParticipantId == participantId
                && (j.State == ParticipantCheckoutState.Ready || j.State == ParticipantCheckoutState.ReviewRequired
                    || j.State == ParticipantCheckoutState.Processing))
            .ExecuteUpdateAsync(setters => setters.SetProperty(j => j.State, ParticipantCheckoutState.Unavailable)
                .SetProperty(j => j.TransactionId, (string?)null).SetProperty(j => j.Amount, (decimal?)null)
                .SetProperty(j => j.Reason, (string?)null).SetProperty(j => j.UpdatedAt, now)
                .SetProperty(j => j.LeaseId, (Guid?)null).SetProperty(j => j.LeaseUntil, (DateTime?)null), ct);
        await tx.CommitAsync(ct);
        return true;
    }
}
