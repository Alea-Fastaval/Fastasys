using Fastasys.ApiService.Contracts;
using System.Data.Common;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Signup.Contracts;
using Fastasys.Modules.Signup.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Signup.Submissions;

internal sealed class SignupSubmissionStore(SignupDbContext db) : ISignupSubmissionStore
{
    public async Task<int> CreateAsync(SignupSubmissionData submission, CancellationToken ct, DbTransaction? transaction = null)
    {
        await using var shared = transaction is null ? null : await Enlist(transaction, ct);
        var owner = shared ?? db;
        var row = new OwnedSignupSubmission();
        owner.Entry(row).CurrentValues.SetValues(submission);
        owner.Submissions.Add(row);
        await owner.SaveChangesAsync(ct);
        return row.Id;
    }

    public async Task<IReadOnlyList<SignupSubmissionData>> ListPendingAsync(CancellationToken ct) =>
        await db.Submissions.AsNoTracking().Where(s => s.ConfirmedAt == null)
            .OrderByDescending(s => s.CreatedAt).ThenByDescending(s => s.Id).ToListAsync(ct);

    // Check eligibility in the delete itself, rather than deleting a row confirmed after it was listed.
    public async Task<int> DeletePendingAsync(int? id, CancellationToken ct)
    {
        var query = db.Submissions.Where(s => s.ConfirmedAt == null && (id == null || s.Id == id));
        if (db.Database.IsRelational()) return await query.ExecuteDeleteAsync(ct);
        var rows = await query.ToListAsync(ct);
        db.Submissions.RemoveRange(rows);
        await db.SaveChangesAsync(ct);
        return rows.Count;
    }

    public async Task<SignupSubmissionData?> ReadLockedAsync(string token, DbTransaction? transaction, CancellationToken ct)
    {
        await using var shared = transaction is null ? null : await Enlist(transaction, ct);
        var owner = shared ?? db;
        if (transaction is not null)
        {
            await owner.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM signup_submissions WHERE \"Token\" = {token} FOR UPDATE", ct);
        }
        return await owner.Submissions.AsNoTracking().SingleOrDefaultAsync(s => s.Token == token, ct);
    }

    public async Task ConfirmAsync(SignupSubmissionData submission, SignupConfirmationMailIntentData? intent,
        DbTransaction? transaction, CancellationToken ct)
    {
        await using var shared = transaction is null ? null : await Enlist(transaction, ct);
        var owner = shared ?? db;
        var row = await owner.Submissions.SingleAsync(s => s.Id == submission.Id, ct);
        if (row.ConfirmedAt is not null) throw new InvalidOperationException("Signup has already been confirmed.");
        row.ConfirmedAt = submission.ConfirmedAt;
        row.ParticipantId = submission.ParticipantId;
        if (intent is not null)
        {
            var held = new OwnedSignupConfirmationMailIntent { TemplateKey = intent.TemplateKey, Language = intent.Language };
            owner.Entry(held).CurrentValues.SetValues(intent);
            if (intent is QueuedSignupConfirmationMailIntentData queued) held.ProtectedSnapshot = queued.ProtectedSnapshot;
            owner.MailIntents.Add(held);
        }
        await owner.SaveChangesAsync(ct);
    }

    public async Task<int> ClearAsync(DbTransaction? transaction, CancellationToken ct)
    {
        await using var shared = transaction is null ? null : await Enlist(transaction, ct);
        var owner = shared ?? db;
        if (owner.Database.IsRelational()) return await owner.Submissions.ExecuteDeleteAsync(ct);
        var rows = await owner.Submissions.ToListAsync(ct);
        owner.Submissions.RemoveRange(rows);
        await owner.SaveChangesAsync(ct);
        return rows.Count;
    }

    private static Task<SignupDbContext> Enlist(DbTransaction transaction, CancellationToken ct) =>
        ModuleDbContexts.EnlistPostgresAsync<SignupDbContext>(transaction, options => new(options), ct);
}
