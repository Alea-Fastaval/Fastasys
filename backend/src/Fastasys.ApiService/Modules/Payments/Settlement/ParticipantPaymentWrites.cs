using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.ApiService.Modules.Payments.Domain;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Payments.Settlement;

internal sealed class ParticipantPaymentWrites(FastasysDbContext db) : IPaymentLedgerFacts
{
    public async Task<bool> HasAuditedPaymentsAsync(int participantId) =>
        await db.ParticipantBankPayments.AnyAsync(row => row.ParticipantId == participantId)
        || await db.Payments.AnyAsync(row => row.ParticipantId == participantId && row.Status == PaymentStatus.Completed
            && row.PaymentProvider == "ForeningLet");

    public Task<bool> HasOpenHostedPaymentAsync(int participantId) =>
        db.Payments.AnyAsync(row => row.ParticipantId == participantId && row.Status == PaymentStatus.Pending
            && row.ProviderAccountReference != null);

    public Task<decimal> ReadBookedPaymentsAsync(CancellationToken ct) =>
        db.Participants.SumAsync(p => (decimal)p.AmountPaid, ct);

    public async Task<IReadOnlyDictionary<int, decimal>> ReadBankReceiptsByYearAsync(CancellationToken ct) =>
        await db.ParticipantBankPayments.AsNoTracking().Where(row => row.ReversedAt == null)
            .GroupBy(row => row.FestivalYear).Select(group => new { Year = group.Key, Amount = group.Sum(item => (decimal)item.Amount) })
            .ToDictionaryAsync(row => row.Year, row => row.Amount, ct);
}
