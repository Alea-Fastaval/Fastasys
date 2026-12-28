using System.Data.Common;
using Fastasys.ApiService.Data;
using Fastasys.Modules.Payments.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Payments.Bank;

public sealed record BankPaymentEntry(int Id, int FestivalYear, DateOnly BookingDate, string BankReference, int Amount,
    decimal BankFee, string? Note, int RecordedBy, DateTime RecordedAt, int? ReversedBy, DateTime? ReversedAt, string? ReversalReason);
public sealed record BankPaymentDraft(int FestivalYear, DateOnly BookingDate, string BankReference, int Amount,
    decimal BankFee, string? Note, int RecordedBy, DateTime RecordedAt);

public interface IBankPaymentLedger
{
    Task<IReadOnlyList<BankPaymentEntry>> ListAsync(int participantId, CancellationToken ct);
    Task<BankPaymentEntry?> FindAsync(int participantId, int paymentId, CancellationToken ct);
    Task<bool> HasReferenceAsync(int year, string bankReference, CancellationToken ct);
    Task<BankPaymentEntry> RecordAsync(int participantId, BankPaymentDraft draft, DbTransaction transaction, CancellationToken ct);
    Task<BankPaymentEntry> ReverseAsync(int participantId, int paymentId, int actor, string reason, DateTime now, DbTransaction transaction, CancellationToken ct);
}

internal sealed class BankPaymentLedger(PaymentsDbContext db, IAuditRequest? auditRequest = null) : IBankPaymentLedger
{
    public async Task<IReadOnlyList<BankPaymentEntry>> ListAsync(int participantId, CancellationToken ct) =>
        (await db.BankPayments.AsNoTracking().Where(row => row.ParticipantId == participantId)
            .OrderByDescending(row => row.BookingDate).ThenByDescending(row => row.Id).ToListAsync(ct)).Select(Entry).ToArray();

    public async Task<BankPaymentEntry?> FindAsync(int participantId, int paymentId, CancellationToken ct)
    {
        var row = await db.BankPayments.AsNoTracking().SingleOrDefaultAsync(row => row.ParticipantId == participantId && row.Id == paymentId, ct);
        return row is null ? null : Entry(row);
    }

    public Task<bool> HasReferenceAsync(int year, string bankReference, CancellationToken ct)
    {
        var normalized = bankReference.ToUpperInvariant();
        return db.BankPayments.AnyAsync(row => row.FestivalYear == year && row.NormalizedReference == normalized && row.ReversedAt == null, ct);
    }

    public async Task<BankPaymentEntry> RecordAsync(int participantId, BankPaymentDraft draft, DbTransaction transaction, CancellationToken ct)
    {
        await using var shared = await EnlistAsync(transaction, ct);
        var payment = new ParticipantBankPayment
        {
            ParticipantId = participantId,
            FestivalYear = draft.FestivalYear,
            BookingDate = draft.BookingDate,
            BankReference = draft.BankReference,
            NormalizedReference = draft.BankReference.ToUpperInvariant(),
            Amount = draft.Amount,
            BankFee = draft.BankFee,
            Note = draft.Note,
            RecordedBy = draft.RecordedBy,
            RecordedAt = draft.RecordedAt,
        };
        shared.BankPayments.Add(payment);
        await shared.SaveChangesAsync(ct);
        return Entry(payment);
    }

    public async Task<BankPaymentEntry> ReverseAsync(int participantId, int paymentId, int actor, string reason, DateTime now, DbTransaction transaction, CancellationToken ct)
    {
        await using var shared = await EnlistAsync(transaction, ct);
        var payment = await shared.BankPayments.SingleOrDefaultAsync(row => row.ParticipantId == participantId && row.Id == paymentId, ct);
        if (payment is null || payment.ReversedAt.HasValue) throw new DbUpdateConcurrencyException("Bank payment changed.");
        payment.ReversedAt = now;
        payment.ReversedBy = actor;
        payment.ReversalReason = reason;
        await shared.SaveChangesAsync(ct);
        return Entry(payment);
    }

    private Task<PaymentsDbContext> EnlistAsync(DbTransaction transaction, CancellationToken ct)
        => ModuleDbContexts.EnlistPostgresAsync<PaymentsDbContext>(transaction, options => new(options, auditRequest), ct);

    private static BankPaymentEntry Entry(ParticipantBankPayment row) => new(row.Id, row.FestivalYear, row.BookingDate, row.BankReference,
        row.Amount, row.BankFee, row.Note, row.RecordedBy, row.RecordedAt, row.ReversedBy, row.ReversedAt, row.ReversalReason);
}
