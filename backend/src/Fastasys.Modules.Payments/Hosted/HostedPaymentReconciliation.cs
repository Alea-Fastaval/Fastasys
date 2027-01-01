using System.Data.Common;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.ApiService.Modules.Payments.Hosted;
using Fastasys.Modules.Payments.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Modules.Payments.Hosted;

public sealed record HostedReconciliationCandidate(int PaymentId, int ParticipantId, int SubmissionId,
    int ExpectedAmountPaid, int Amount, string TransactionId, string Provider, string Account, string MemberId, string InvoiceId,
    DateTime CreatedAt, DateTime ReconcileAfter);

public interface IHostedPaymentReconciliation
{
    bool Enabled { get; }
    Task<HostedReconciliationCandidate?> ClaimAsync(CancellationToken ct);
    Task<PaymentEvidence> ReadEvidenceAsync(HostedReconciliationCandidate candidate, CancellationToken ct);
    Task<bool> CompleteAsync(HostedReconciliationCandidate candidate, DbTransaction transaction, CancellationToken ct, PaymentReceiptMailIntent? receipt = null);
    Task MarkReviewAsync(HostedReconciliationCandidate candidate, string reason, CancellationToken ct);
}

internal sealed class HostedPaymentReconciliation(PaymentsDbContext db, IHostedPaymentProvider provider,
    IOptions<ParticipantCheckoutOptions> settings, IHostEnvironment environment, TimeProvider clock) : IHostedPaymentReconciliation
{
    public bool Enabled => settings.Value.Allows(environment) && settings.Value.EnableVerifiedReconciliation
        && settings.Value.ActiveProvider == provider.Key && provider.IsConfigured;

    public async Task<HostedReconciliationCandidate?> ClaimAsync(CancellationToken ct)
    {
        if (!Enabled) return null;
        var now = clock.GetUtcNow().UtcDateTime;
        // Bound provider polling and reserve the next check before a slow read; a lost
        // response affects the cadence only, never creates a second provider charge.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var rows = await db.Payments.FromSqlInterpolated($"""
            SELECT * FROM "Payments"
            WHERE "Status" = {(int)PaymentStatus.Pending} AND "CheckoutStage" = {(int)CheckoutPreparationStage.InvoiceKnown}
              AND "PaymentProvider" = {provider.Key} AND "ProviderAccountReference" = {provider.AccountReference}
              AND "SignupSubmissionId" IS NOT NULL AND "ExpectedAmountPaid" IS NOT NULL
              AND "ProviderMemberId" IS NOT NULL AND "ProviderInvoiceId" IS NOT NULL
              AND "ReconciliationReviewReason" IS NULL AND "ReconcileAfter" <= {now}
              AND "Currency" = 'DKK' AND "Amount" > 0 AND "Amount" <= 10000000 AND trunc("Amount") = "Amount"
            ORDER BY "ReconcileAfter", "Id" LIMIT 1 FOR UPDATE SKIP LOCKED
            """).AsNoTracking().ToListAsync(ct);
        if (rows.SingleOrDefault() is not { } row) return null;
        var next = now.AddMinutes(5);
        // Use the rounded timestamp returned by PostgreSQL (microsecond precision).
        next = new DateTime(next.Ticks - next.Ticks % 10, DateTimeKind.Utc);
        await db.Payments.Where(p => p.Id == row.Id).ExecuteUpdateAsync(setters => setters.SetProperty(p => p.ReconcileAfter, next), ct);
        await tx.CommitAsync(ct);
        return new(row.Id, row.ParticipantId, row.SignupSubmissionId!.Value, row.ExpectedAmountPaid!.Value,
            decimal.ToInt32(row.Amount), row.TransactionId, row.PaymentProvider, row.ProviderAccountReference!,
            row.ProviderMemberId!, row.ProviderInvoiceId!, row.CreatedAt, next);
    }

    public Task<PaymentEvidence> ReadEvidenceAsync(HostedReconciliationCandidate candidate, CancellationToken ct)
        => Enabled && candidate.Provider == provider.Key && candidate.Account == provider.AccountReference
            ? provider.ReadEvidenceAsync(candidate.MemberId, candidate.InvoiceId, candidate.Amount, candidate.CreatedAt, ct)
            : Task.FromResult(PaymentEvidence.ManualReviewRequired);

    private IQueryable<Payment> Matching(PaymentsDbContext owner, HostedReconciliationCandidate c) =>
        owner.Payments.Where(p => p.Id == c.PaymentId && p.Status == PaymentStatus.Pending
            && p.CheckoutStage == CheckoutPreparationStage.InvoiceKnown && p.ReconciliationReviewReason == null
            && p.ReconcileAfter == c.ReconcileAfter && p.ParticipantId == c.ParticipantId
            && p.SignupSubmissionId == c.SubmissionId && p.ExpectedAmountPaid == c.ExpectedAmountPaid
            && p.TransactionId == c.TransactionId && p.Currency == "DKK" && p.Amount == c.Amount
            && p.PaymentProvider == c.Provider && p.ProviderAccountReference == c.Account
            && p.ProviderMemberId == c.MemberId && p.ProviderInvoiceId == c.InvoiceId);

    public async Task<bool> CompleteAsync(HostedReconciliationCandidate candidate, DbTransaction transaction, CancellationToken ct, PaymentReceiptMailIntent? receipt = null)
    {
        if (!Enabled || candidate.Provider != provider.Key || candidate.Account != provider.AccountReference) return false;
        // The workflow must commit the same transaction with the canonical participant
        // balance; if either write fails, neither can become a settled accounting entry.
        await using var owner = await ModuleDbContexts.EnlistPostgresAsync<PaymentsDbContext>(transaction, options => new(options), ct);
        var now = clock.GetUtcNow().UtcDateTime;
        if (await Matching(owner, candidate).ExecuteUpdateAsync(setters => setters
                .SetProperty(p => p.Status, PaymentStatus.Completed).SetProperty(p => p.CompletedAt, now)
                .SetProperty(p => p.ProtectedCheckoutUrl, (string?)null).SetProperty(p => p.CheckoutVerifiedAt, (DateTime?)null)
                .SetProperty(p => p.ReceiptMailState, receipt == null ? null : (PaymentReceiptMailState?)receipt.State)
                .SetProperty(p => p.ProtectedReceiptSnapshot, receipt == null ? null : receipt.ProtectedSnapshot)
                .SetProperty(p => p.ReceiptMailUpdatedAt, receipt == null ? null : (DateTime?)now)
                .SetProperty(p => p.ReceiptMailReason, receipt == null ? null : receipt.Reason)
                .SetProperty(p => p.ReconcileAfter, (DateTime?)null), ct) != 1) return false;
        await owner.CheckoutJobs.Where(j => j.ParticipantId == candidate.ParticipantId && j.SubmissionId == candidate.SubmissionId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(j => j.State, ParticipantCheckoutState.Settled)
                .SetProperty(j => j.TransactionId, candidate.TransactionId).SetProperty(j => j.Amount, (decimal?)0)
                .SetProperty(j => j.Reason, (string?)null).SetProperty(j => j.UpdatedAt, now)
                .SetProperty(j => j.LeaseId, (Guid?)null).SetProperty(j => j.LeaseUntil, (DateTime?)null), ct);
        return true;
    }

    public async Task MarkReviewAsync(HostedReconciliationCandidate candidate, string reason, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var now = clock.GetUtcNow().UtcDateTime;
        if (await Matching(db, candidate).ExecuteUpdateAsync(setters => setters
                .SetProperty(p => p.ReconciliationReviewReason, reason).SetProperty(p => p.ReconcileAfter, (DateTime?)null)
                .SetProperty(p => p.ProtectedCheckoutUrl, (string?)null).SetProperty(p => p.CheckoutVerifiedAt, (DateTime?)null), ct) == 1)
            await db.CheckoutJobs.Where(j => j.ParticipantId == candidate.ParticipantId && j.SubmissionId == candidate.SubmissionId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(j => j.State, ParticipantCheckoutState.ReviewRequired)
                    .SetProperty(j => j.Reason, reason).SetProperty(j => j.UpdatedAt, now)
                    .SetProperty(j => j.LeaseId, (Guid?)null).SetProperty(j => j.LeaseUntil, (DateTime?)null), ct);
        await tx.CommitAsync(ct);
    }
}
