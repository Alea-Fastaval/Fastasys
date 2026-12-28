using Fastasys.ApiService.Contracts;
using System.Data.Common;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Services;
using Fastasys.Modules.Participants.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Participants.Profile;

internal sealed class ParticipantCoreWrites(ParticipantsDbContext db, IAuditRequest? auditRequest = null,
    AmountPaidLogInterceptor? paymentLogger = null) : IParticipantCoreWrites
{
    public async Task<string?> RenewPasswordAsync(int id, CancellationToken ct)
    {
        var row = await db.Participants.FindAsync([id], ct);
        if (row is null) return null;
        var password = ParticipantPasswords.Renew(row);
        row.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return password;
    }

    public async Task<ParticipantArrivalWriteOutcome> ApplyArrivalAsync(ParticipantArrivalMutation mutation, CancellationToken ct)
    {
        var row = await db.Participants.SingleOrDefaultAsync(p => p.Id == mutation.ParticipantId, ct);
        var refusal = ParticipantArrivalRules.Refusal(row, mutation);
        if (refusal != ParticipantArrivalWriteOutcome.Saved) return refusal;
        ParticipantArrivalRules.Apply(row!, mutation);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        {
            var current = await db.Participants.AsNoTracking().SingleOrDefaultAsync(p => p.Id == mutation.ParticipantId, ct);
            var outcome = ParticipantArrivalRules.Refusal(current, mutation);
            return outcome == ParticipantArrivalWriteOutcome.Saved ? ParticipantArrivalWriteOutcome.PaymentChanged : outcome;
        }
        return ParticipantArrivalWriteOutcome.Saved;
    }

    public async Task ApplyPaymentBalanceAsync(int id, int expectedAmountPaid, DateTime? expectedCheckedInAt, int delta,
        DateTime now, DbTransaction transaction, CancellationToken ct)
    {
        await using var shared = await EnlistAsync(transaction, ct);
        var row = await shared.Participants.SingleOrDefaultAsync(p => p.Id == id, ct);
        if (row is null || row.AmountPaid != expectedAmountPaid || row.CheckedInAt != expectedCheckedInAt)
            throw new DbUpdateConcurrencyException("Participant balance changed.");
        row.AmountPaid = checked(row.AmountPaid + delta);
        row.UpdatedAt = now;
        await shared.SaveChangesAsync(ct);
    }

    public async Task<ParticipantInsertResult> InsertSignupAsync(ParticipantProfileData input, DateTime now, DbTransaction? transaction, CancellationToken ct)
    {
        await using var shared = await RequireEnlistAsync(transaction, ct);
        var row = new Participant();
        shared.Entry(row).CurrentValues.SetValues(input);
        var password = ParticipantPasswords.Renew(row);
        row.CreatedAt = now;
        const int attempts = 3;
        for (var attempt = 1; ; attempt++)
        {
            var usedIds = await shared.Participants.Select(p => p.Id).ToListAsync(ct);
            row.Id = ParticipantRules.LowestFreeId(usedIds);
            shared.Participants.Add(row);
            try
            {
                await shared.SaveChangesAsync(ct);
                return new(row.Id, password, row.PasswordHash!);
            }
            catch (DbUpdateException) when (attempt < attempts)
            {
                shared.Entry(row).State = EntityState.Detached;
            }
        }
    }

    public async Task ConfirmSignupAsync(int id, IReadOnlyDictionary<string, object?> fields, int expectedAmountPaid,
        DateTime? expectedCheckedInAt, DbTransaction? transaction, CancellationToken ct)
    {
        await using var shared = await RequireEnlistAsync(transaction, ct);
        var row = await shared.Participants.SingleOrDefaultAsync(p => p.Id == id, ct);
        if (row is null || row.AmountPaid != expectedAmountPaid || row.CheckedInAt != expectedCheckedInAt)
            throw new DbUpdateConcurrencyException("Participant changed before confirmation.");
        // The caller supplies only server-derived modified fields from the existing signup evaluator.
        // Never allow identity or settled-payment columns to be overwritten by a signup.
        var entry = shared.Entry(row);
        foreach (var (field, value) in fields)
        {
            if (field is nameof(Participant.Id) or nameof(Participant.AmountPaid) or nameof(Participant.CheckedInAt)
                or nameof(Participant.CheckInBalance) or nameof(Participant.PasswordHash)
                or nameof(Participant.FailedPasswordAttempts) or nameof(Participant.PasswordLockedUntil))
                throw new InvalidOperationException("Signup may not change identity, authentication or settled payment fields.");
            entry.Property(field).CurrentValue = value;
        }
        await shared.SaveChangesAsync(ct);
    }

    public async Task RemoveAsync(int id, DbTransaction? transaction, CancellationToken ct)
    {
        await using var shared = await RequireEnlistAsync(transaction, ct);
        var participant = await shared.Participants.SingleAsync(row => row.Id == id, ct);
        shared.Participants.Remove(participant);
        await shared.SaveChangesAsync(ct);
    }

    public async Task ClearAsync(DbTransaction? transaction, CancellationToken ct)
    {
        await using var shared = await RequireEnlistAsync(transaction, ct);
        shared.Participants.RemoveRange(await shared.Participants.ToListAsync(ct));
        await shared.SaveChangesAsync(ct);
    }

    private Task<ParticipantsDbContext> RequireEnlistAsync(DbTransaction? transaction, CancellationToken ct) =>
        EnlistAsync(transaction ?? throw new InvalidOperationException("Participant writes require the shared lifecycle transaction."), ct);

    private Task<ParticipantsDbContext> EnlistAsync(DbTransaction transaction, CancellationToken ct)
        => ModuleDbContexts.EnlistPostgresAsync<ParticipantsDbContext>(transaction, options =>
        {
            if (paymentLogger is not null) options = new DbContextOptionsBuilder<ParticipantsDbContext>(options).AddInterceptors(paymentLogger).Options;
            return new(options, auditRequest);
        }, ct);
}
