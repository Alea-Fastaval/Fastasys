using System.ComponentModel.DataAnnotations;
using Fastasys.ApiService.Modules.Finance.Contracts;

namespace Fastasys.ApiService.Modules.Finance.Receipts;

public record ReceiptAllocationInput(int ScopeId, Guid BudgetLineId, decimal Amount);
public record ReceiptInput(
    Guid? Stamp,
    DateOnly Date,
    [Required, StringLength(200)] string Description,
    [Required, StringLength(150)] string Purchaser,
    [StringLength(1000)] string? Note,
    decimal Amount,
    bool IsPersonalExpense,
    [Required, MaxLength(50)] ReceiptAllocationInput[] Allocations
);
public record ReceiptAction(Guid Stamp, [Required, RegularExpression("^(post|void|reimburse)$")] string Action,
    [StringLength(1000)] string? Reason, DateOnly? PaymentDate);

public record ReceiptAttachment(byte[] Bytes, string Filename);

public interface IFinanceReceipts
{
    const int MaxFile = 5 * 1024 * 1024;
    Task<object> ListAsync(int year, CancellationToken ct);
    Task<object> BudgetLinesAsync(int year, IReadOnlyDictionary<int, string> owners, CancellationToken ct);
    Task<FinanceResult> SaveAsync(int year, int? id, int actor, ReceiptInput input, DateOnly today, DateTime now, CancellationToken ct);
    Task<FinanceResult> AttachAsync(int year, int id, Guid stamp, long length, Func<Stream, CancellationToken, Task> copy, CancellationToken ct);
    Task<ReceiptAttachment?> DownloadAsync(int year, int id, CancellationToken ct);
    Task<FinanceResult> ChangeAsync(int year, int id, int actor, ReceiptAction input, DateOnly today, DateTime now, CancellationToken ct);
}
