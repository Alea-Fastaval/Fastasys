using Fastasys.ApiService.Data.Entities;
using Fastasys.Modules.Payments.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Payments.Hosted;

public enum PaymentReceiptMailState { HeldForReview = 1, Queued = 2, Sending = 3, Sent = 4, ReviewRequired = 5, Superseded = 6 }

public sealed record PaymentReceiptMailIntent(PaymentReceiptMailState State, string? ProtectedSnapshot, string? Reason = null);
public sealed record PaymentReceiptMailLease(int PaymentId, int ParticipantId, int SubmissionId, int Amount, string ProtectedSnapshot);

public interface IHostedPaymentReceiptDispatch
{
    Task<PaymentReceiptMailLease?> ClaimAsync(CancellationToken ct);
    Task<bool> IsCurrentAsync(PaymentReceiptMailLease lease, CancellationToken ct);
    Task CompleteAsync(PaymentReceiptMailLease lease, PaymentReceiptMailState state, string? reason, CancellationToken ct);
}

// One durable receipt intent per actual settled payment. Neither a stale Sending claim nor an uncertain
// transport response is retried: the provider or SMTP may already have accepted the earlier operation.
internal sealed class HostedPaymentReceiptDispatch(PaymentsDbContext db, TimeProvider clock) : IHostedPaymentReceiptDispatch
{
    public async Task<PaymentReceiptMailLease?> ClaimAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await db.Payments.Where(p => p.ReceiptMailState == PaymentReceiptMailState.Sending && p.ReceiptMailUpdatedAt < now.AddMinutes(-5))
            .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.ReceiptMailState, PaymentReceiptMailState.ReviewRequired)
                .SetProperty(p => p.ReceiptMailReason, "deliveryUncertain").SetProperty(p => p.ReceiptMailUpdatedAt, now)
                .SetProperty(p => p.ProtectedReceiptSnapshot, (string?)null), ct);
        await db.Payments.Where(p => p.ReceiptMailState == PaymentReceiptMailState.Queued && p.Status != PaymentStatus.Completed)
            .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.ReceiptMailState, PaymentReceiptMailState.Superseded)
                .SetProperty(p => p.ReceiptMailReason, "paymentChanged").SetProperty(p => p.ReceiptMailUpdatedAt, now)
                .SetProperty(p => p.ProtectedReceiptSnapshot, (string?)null), ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var rows = await db.Payments.FromSqlInterpolated($"""
            SELECT * FROM "Payments" WHERE "ReceiptMailState" = {(int)PaymentReceiptMailState.Queued}
                AND "Status" = {(int)PaymentStatus.Completed} AND "PaymentProvider" = 'ForeningLet'
                AND "SignupSubmissionId" IS NOT NULL AND "CompletedAt" IS NOT NULL AND "Currency" = 'DKK'
                AND "Amount" > 0 AND "Amount" <= 10000000 AND trunc("Amount") = "Amount"
                AND "ProtectedReceiptSnapshot" IS NOT NULL
            ORDER BY "CompletedAt", "Id" LIMIT 1 FOR UPDATE SKIP LOCKED
            """).AsNoTracking().ToListAsync(ct);
        if (rows.SingleOrDefault() is not { } row) return null;
        await db.Payments.Where(p => p.Id == row.Id && p.ReceiptMailState == PaymentReceiptMailState.Queued)
            .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.ReceiptMailState, PaymentReceiptMailState.Sending)
                .SetProperty(p => p.ReceiptMailUpdatedAt, now), ct);
        await tx.CommitAsync(ct);
        return new(row.Id, row.ParticipantId, row.SignupSubmissionId!.Value, decimal.ToInt32(row.Amount), row.ProtectedReceiptSnapshot!);
    }

    public Task<bool> IsCurrentAsync(PaymentReceiptMailLease lease, CancellationToken ct) => db.Payments.AnyAsync(p =>
        p.Id == lease.PaymentId && p.ParticipantId == lease.ParticipantId && p.SignupSubmissionId == lease.SubmissionId
        && p.Amount == lease.Amount && p.Currency == "DKK" && p.PaymentProvider == "ForeningLet" && p.CompletedAt != null
        && p.Status == PaymentStatus.Completed && p.ReceiptMailState == PaymentReceiptMailState.Sending, ct);

    public async Task CompleteAsync(PaymentReceiptMailLease lease, PaymentReceiptMailState state, string? reason, CancellationToken ct)
    {
        if (state is not (PaymentReceiptMailState.Sent or PaymentReceiptMailState.ReviewRequired or PaymentReceiptMailState.Superseded))
            throw new ArgumentOutOfRangeException(nameof(state));
        await db.Payments.Where(p => p.Id == lease.PaymentId && p.ReceiptMailState == PaymentReceiptMailState.Sending)
            .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.ReceiptMailState, state)
                .SetProperty(p => p.ReceiptMailReason, reason).SetProperty(p => p.ReceiptMailUpdatedAt, clock.GetUtcNow().UtcDateTime)
                .SetProperty(p => p.ProtectedReceiptSnapshot, (string?)null), ct);
    }
}
