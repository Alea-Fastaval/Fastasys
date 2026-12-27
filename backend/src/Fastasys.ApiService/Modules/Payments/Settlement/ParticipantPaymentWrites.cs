using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.ApiService.Modules.Payments.Domain;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Payments.Settlement;

internal sealed class ParticipantPaymentWrites(FastasysDbContext db) : IParticipantPaymentWrites, IPaymentLedgerFacts
{
    public Task<bool> HasAuditedPaymentsAsync(int participantId) =>
        db.ParticipantBankPayments.AnyAsync(row => row.ParticipantId == participantId);

    public Task<decimal> ReadBookedPaymentsAsync(CancellationToken ct) =>
        db.Participants.SumAsync(p => (decimal)p.AmountPaid, ct);

    public async Task<IReadOnlyDictionary<int, decimal>> ReadBankReceiptsByYearAsync(CancellationToken ct) =>
        await db.ParticipantBankPayments.AsNoTracking().Where(row => row.ReversedAt == null)
            .GroupBy(row => row.FestivalYear).Select(group => new { Year = group.Key, Amount = group.Sum(item => (decimal)item.Amount) })
            .ToDictionaryAsync(row => row.Year, row => row.Amount, ct);

    public async Task<bool> TryStageLegacyAmountAsync(int participantId, int? amount)
    {
        if (await HasAuditedPaymentsAsync(participantId)) return false;
        if (amount.HasValue) (await db.Participants.FindAsync(participantId))!.AmountPaid = amount.Value;
        return true;
    }

    public async Task<int> StageCheckInAsync(int participantId, decimal checkInTotal, DateOnly date, bool addPaymentNote, CancellationToken ct)
    {
        var participant = (await db.Participants.FindAsync([participantId], ct))!;
        var (total, balance) = ArrivalSettlement.Settle(participant.AmountPaid, checkInTotal);
        participant.CheckInBalance = balance;
        participant.AmountPaid = total;
        if (addPaymentNote && balance != 0)
            participant.PaymentNote += "\n" + ArrivalSettlement.PaymentNoteLine(balance, date);
        return balance;
    }

    public async Task<bool> StageUndoCheckInAsync(int participantId, CancellationToken ct)
    {
        var participant = (await db.Participants.FindAsync([participantId], ct))!;
        if (participant.CheckInBalance is not int balance || balance == 0) return false;
        participant.AmountPaid -= balance;
        participant.CheckInBalance = null;
        return true;
    }
}
