using Fastasys.ApiService.Modules.Payments.Hosted;
using System.Data.Common;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.Modules.Payments.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Payments.Hosted;

internal sealed class ParticipantCheckoutQueue(PaymentsDbContext db, TimeProvider clock, IHostedPaymentOperations operations) : IParticipantCheckoutQueue
{
    public bool Enabled => operations.ParticipantCheckoutEnabled();
    // Up to two bounded provider calls (90 seconds each), plus persistence/encryption.
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(5);

    public async Task EnqueueAsync(int participantId, int submissionId, DbTransaction? transaction, CancellationToken ct)
    {
        await using var shared = transaction is null ? null : await ModuleDbContexts.EnlistPostgresAsync<PaymentsDbContext>(transaction, options => new(options), ct);
        var owner = shared ?? db;
        var now = clock.GetUtcNow().UtcDateTime;
        // A duplicate enqueue is harmless, including within the cross-module confirmation transaction.
        await owner.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO payment_checkout_jobs ("SubmissionId", "ParticipantId", "State", "CreatedAt", "UpdatedAt")
            VALUES ({submissionId}, {participantId}, {(int)ParticipantCheckoutState.Queued}, {now}, {now})
            ON CONFLICT ("SubmissionId") DO NOTHING
            """, ct);
    }

    public Task<ParticipantCheckoutJob?> ReadAsync(int participantId, int submissionId, CancellationToken ct) =>
        db.CheckoutJobs.AsNoTracking().Where(j => j.ParticipantId == participantId && j.SubmissionId == submissionId)
            .Select(j => new ParticipantCheckoutJob(j.SubmissionId, j.ParticipantId, j.State, j.UpdatedAt, j.TransactionId, j.Amount, j.Reason))
            .SingleOrDefaultAsync(ct);

    public async Task<IAsyncDisposable?> TryAcquirePreparationAsync(CheckoutJobLease lease, CancellationToken ct)
    {
        var fence = await ParticipantCheckoutFence.TrySessionAsync(db, lease.ParticipantId, ct);
        if (fence is null) return null;
        try
        {
            // A lease may have expired, been replaced or cleared by the finance closure while waiting.
            var now = clock.GetUtcNow().UtcDateTime;
            if (await db.CheckoutJobs.AsNoTracking().AnyAsync(j => j.ParticipantId == lease.ParticipantId
                && j.SubmissionId == lease.SubmissionId && j.State == ParticipantCheckoutState.Processing
                && j.LeaseId == lease.LeaseId && j.LeaseUntil > now, ct)) return fence;
            await fence.DisposeAsync();
            return null;
        }
        catch
        {
            await fence.DisposeAsync();
            throw;
        }
    }

    public Task<string?> WithdrawalBlockAsync(int participantId, int submissionId, CancellationToken ct) =>
        WithdrawalBlock(db, participantId, submissionId, ct);

    public async Task<string?> StopForWithdrawalAsync(int participantId, int submissionId, DbTransaction transaction, CancellationToken ct)
    {
        await using var owner = await ModuleDbContexts.EnlistPostgresAsync<PaymentsDbContext>(transaction, options => new(options), ct);
        if (!await ParticipantCheckoutFence.TryTransactionAsync(owner, participantId, ct)) return "paymentProcessing";
        // Claim and enqueue/requeue may race with staff review. Lock existing jobs before checking or stopping them.
        await owner.Database.ExecuteSqlInterpolatedAsync($"""
            SELECT 1 FROM payment_checkout_jobs WHERE "ParticipantId" = {participantId} FOR UPDATE
            """, ct);
        if (await WithdrawalBlock(owner, participantId, submissionId, ct) is { } reason) return reason;
        await owner.CheckoutJobs.Where(j => j.ParticipantId == participantId && j.State == ParticipantCheckoutState.Queued)
            .ExecuteUpdateAsync(setters => setters.SetProperty(j => j.State, ParticipantCheckoutState.Unavailable)
                .SetProperty(j => j.Reason, "juniorOfferWithdrawn")
                .SetProperty(j => j.UpdatedAt, clock.GetUtcNow().UtcDateTime), ct);
        return null;
    }

    private static async Task<string?> WithdrawalBlock(PaymentsDbContext owner, int participantId, int submissionId, CancellationToken ct)
    {
        // A reversed bank entry may leave the current balance at zero but remains real payment history.
        if (await owner.BankPayments.AsNoTracking().AnyAsync(p => p.ParticipantId == participantId, ct))
            return "paymentHistory";
        var attempts = await owner.Payments.AsNoTracking().Where(p => p.ParticipantId == participantId)
            .Select(p => new
            {
                p.Status,
                p.CheckoutStage,
                p.ProviderInvoiceId,
                p.ProviderAccountReference,
                p.ManuallyClosedAt,
                p.ManuallyClosedBy,
                HasClosureReason = p.ManualClosureReason != null && p.ManualClosureReason != ""
            }).ToListAsync(ct);
        if (attempts.Any(p => p.Status is PaymentStatus.Completed or PaymentStatus.Refunded))
            return "paymentHistory";
        if (attempts.Any(p => p.Status == PaymentStatus.Pending))
            return "paymentPending";
        // Only finance's recorded verified permanent closure of a known invoice can clear an existing provider attempt.
        if (attempts.Any(p => p.Status != PaymentStatus.Cancelled
            || p.CheckoutStage != CheckoutPreparationStage.InvoiceKnown || p.ProviderInvoiceId == null || p.ProviderAccountReference == null
            || p.ManuallyClosedAt == null || p.ManuallyClosedBy == null || !p.HasClosureReason))
            return "paymentReviewRequired";
        var jobs = await owner.CheckoutJobs.AsNoTracking().Where(j => j.ParticipantId == participantId)
            .Select(j => new { j.State, j.SubmissionId }).ToListAsync(ct);
        if (jobs.Any(j => j.State == ParticipantCheckoutState.Processing)) return "paymentProcessing";
        if (jobs.Any(j => j.State is ParticipantCheckoutState.Ready or ParticipantCheckoutState.ReviewRequired or ParticipantCheckoutState.Settled))
            return "paymentReviewRequired";
        if (!jobs.Any(j => j.SubmissionId == submissionId)) return "paymentReviewRequired";
        return null;
    }

    public async Task<CheckoutJobLease?> ClaimAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var rows = await db.CheckoutJobs.FromSqlInterpolated($"""
            SELECT * FROM payment_checkout_jobs
            WHERE "State" = {(int)ParticipantCheckoutState.Queued}
               OR ("State" = {(int)ParticipantCheckoutState.Processing} AND "LeaseUntil" <= {now})
            ORDER BY "CreatedAt", "SubmissionId"
            LIMIT 1 FOR UPDATE SKIP LOCKED
            """).ToListAsync(ct);
        var job = rows.SingleOrDefault();
        if (job is null) return null;
        var lease = Guid.NewGuid();
        job.State = ParticipantCheckoutState.Processing;
        job.LeaseId = lease;
        job.LeaseUntil = now + LeaseDuration;
        job.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new(job.SubmissionId, job.ParticipantId, lease);
    }

    public async Task CompleteAsync(CheckoutJobLease lease, ParticipantCheckoutState state, string? transactionId,
        decimal? amount, string? reason, CancellationToken ct)
    {
        if (state is ParticipantCheckoutState.Queued or ParticipantCheckoutState.Processing)
            throw new ArgumentOutOfRangeException(nameof(state));
        var now = clock.GetUtcNow().UtcDateTime;
        // A stalled worker cannot overwrite the result of a later lease. No external URL or PII is stored here.
        await db.CheckoutJobs.Where(j => j.SubmissionId == lease.SubmissionId && j.ParticipantId == lease.ParticipantId
                && j.State == ParticipantCheckoutState.Processing && j.LeaseId == lease.LeaseId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(j => j.State, state)
                .SetProperty(j => j.TransactionId, transactionId).SetProperty(j => j.Amount, amount)
                .SetProperty(j => j.Reason, reason).SetProperty(j => j.UpdatedAt, now)
                .SetProperty(j => j.LeaseId, (Guid?)null).SetProperty(j => j.LeaseUntil, (DateTime?)null), ct);
    }

    public async Task RequeueAsync(int participantId, int submissionId, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        // Never retry ambiguous/manual-review jobs automatically. Ready status may be refreshed if its
        // provider, amount or verification time changed; the durable payment guard still prevents duplicates.
        await db.CheckoutJobs.Where(j => j.ParticipantId == participantId && j.SubmissionId == submissionId
                && (j.State == ParticipantCheckoutState.Ready || j.State == ParticipantCheckoutState.Unavailable
                    || j.State == ParticipantCheckoutState.Settled))
            .ExecuteUpdateAsync(setters => setters.SetProperty(j => j.State, ParticipantCheckoutState.Queued)
                .SetProperty(j => j.UpdatedAt, now).SetProperty(j => j.TransactionId, (string?)null)
                .SetProperty(j => j.Amount, (decimal?)null).SetProperty(j => j.Reason, (string?)null), ct);
    }
}
