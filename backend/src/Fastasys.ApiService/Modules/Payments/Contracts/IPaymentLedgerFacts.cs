namespace Fastasys.ApiService.Modules.Payments.Contracts;

public interface IPaymentLedgerFacts
{
    Task<bool> HasAuditedPaymentsAsync(int participantId);
    Task<bool> HasOpenHostedPaymentAsync(int participantId);
    Task<decimal> ReadBookedPaymentsAsync(CancellationToken ct);
    Task<IReadOnlyDictionary<int, decimal>> ReadBankReceiptsByYearAsync(CancellationToken ct);
}
