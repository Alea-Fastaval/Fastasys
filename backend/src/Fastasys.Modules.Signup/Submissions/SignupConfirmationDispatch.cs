using System.Data.Common;
using Fastasys.Persistence;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Signup.Contracts;
using Fastasys.Modules.Signup.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Signup.Submissions;

internal sealed class SignupConfirmationDispatch(SignupDbContext db, TimeProvider clock) : ISignupConfirmationDispatch
{
    public Task<SignupMailDispatchStatus?> ReadStatusAsync(int submissionId, CancellationToken ct) =>
        db.MailIntents.AsNoTracking().Where(m => m.SignupSubmissionId == submissionId)
            .Select(m => new SignupMailDispatchStatus(m.State, m.Attempts, m.DeliveredAt, m.FailureReason)).SingleOrDefaultAsync(ct);

    public async Task<SignupMailLease?> ClaimAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        // SMTP cannot guarantee idempotency after a lost response. An expired sending
        // lease needs manual review, never automatic retry or release of historical held rows.
        await db.MailIntents.Where(m => m.State == SignupConfirmationMailState.Sending && m.DispatchStartedAt < now.AddMinutes(-5))
            .ExecuteUpdateAsync(setters => setters.SetProperty(m => m.State, SignupConfirmationMailState.ReviewRequired)
                .SetProperty(m => m.FailureReason, "deliveryUncertain").SetProperty(m => m.DispatchLeaseId, (Guid?)null), ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var rows = await db.MailIntents.FromSqlInterpolated($"""
            SELECT * FROM signup_confirmation_mail_intents WHERE "State" = 'Queued' AND "ProtectedSnapshot" IS NOT NULL
            ORDER BY "RecordedAt", "SignupSubmissionId" LIMIT 1 FOR UPDATE SKIP LOCKED
            """).AsNoTracking().ToListAsync(ct);
        var intent = rows.SingleOrDefault();
        if (intent is null) return null;
        var lease = Guid.NewGuid();
        await db.MailIntents.Where(m => m.SignupSubmissionId == intent.SignupSubmissionId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(m => m.State, SignupConfirmationMailState.Sending)
                .SetProperty(m => m.DispatchStartedAt, now).SetProperty(m => m.DispatchLeaseId, lease)
                .SetProperty(m => m.Attempts, m => m.Attempts + 1), ct);
        await tx.CommitAsync(ct);
        return new(intent.SignupSubmissionId, lease, intent.TemplateKey, intent.Language, intent.ProtectedSnapshot!);
    }

    public async Task CompleteAsync(SignupMailLease lease, SignupConfirmationMailState state, string? reason, CancellationToken ct)
    {
        if (state is not (SignupConfirmationMailState.Sent or SignupConfirmationMailState.ReviewRequired or SignupConfirmationMailState.Superseded))
            throw new ArgumentOutOfRangeException(nameof(state));
        var now = clock.GetUtcNow().UtcDateTime;
        await db.MailIntents.Where(m => m.SignupSubmissionId == lease.SubmissionId && m.State == SignupConfirmationMailState.Sending
                && m.DispatchLeaseId == lease.LeaseId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(m => m.State, state)
                .SetProperty(m => m.DeliveredAt, m => state == SignupConfirmationMailState.Sent ? now : m.DeliveredAt)
                .SetProperty(m => m.FailureReason, reason).SetProperty(m => m.DispatchLeaseId, (Guid?)null), ct);
    }

    public async Task<bool> SuppressUnsentOfferAsync(int submissionId, DbTransaction transaction, CancellationToken ct)
    {
        await using var owner = await ModuleDbContexts.EnlistPostgresAsync<SignupDbContext>(transaction, options => new(options), ct);
        await owner.Database.ExecuteSqlInterpolatedAsync($"""
            SELECT 1 FROM signup_confirmation_mail_intents WHERE "SignupSubmissionId" = {submissionId} FOR UPDATE
            """, ct);
        var intent = await owner.MailIntents.SingleOrDefaultAsync(m => m.SignupSubmissionId == submissionId, ct);
        if (intent?.Kind != SignupConfirmationMailKind.JuniorOffer) return false;
        // A sent message is historical evidence. Never silently retry or suppress uncertain/in-flight SMTP.
        if (intent.State == SignupConfirmationMailState.Sent) return true;
        if (intent.State != SignupConfirmationMailState.Queued) return false;
        intent.State = SignupConfirmationMailState.Superseded;
        intent.FailureReason = "juniorOfferWithdrawn";
        await owner.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> ResendAsync(int submissionId, bool acknowledgeUncertainDelivery, CancellationToken ct)
    {
        // Explicit staff action, only on a previously opted-in protected intent. Double taps while queued/sending
        // cannot enqueue another message. Keep the prior receipt timestamp and attempt count.
        return await db.MailIntents.Where(m => m.SignupSubmissionId == submissionId && m.ProtectedSnapshot != null
                && (m.State == SignupConfirmationMailState.Sent
                    || (acknowledgeUncertainDelivery && m.State == SignupConfirmationMailState.ReviewRequired)))
            .ExecuteUpdateAsync(setters => setters.SetProperty(m => m.State, SignupConfirmationMailState.Queued)
                .SetProperty(m => m.FailureReason, (string?)null).SetProperty(m => m.DispatchLeaseId, (Guid?)null), ct) == 1;
    }
}
