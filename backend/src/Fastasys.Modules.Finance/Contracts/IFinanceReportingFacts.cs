using System.Data.Common;
using Fastasys.ApiService.Modules.Finance.Domain;

namespace Fastasys.ApiService.Modules.Finance.Contracts;

public record ApprovedBudgetFact(int Year, int ScopeId, BudgetLine[] Lines);
public record BookedAllocationFact(int Year, int ScopeId, Guid BudgetLineId, string Post, decimal Amount);
public record FinanceSnapshot(ApprovedBudgetFact[] Budgets, BookedAllocationFact[] Allocations, IReadOnlyDictionary<int, int> ReceiptCounts);

public interface IFinanceReportingFacts
{
    Task<FinanceSnapshot> ReadAsync(DbTransaction? transaction, int[]? budgetYears, bool includeBookings, CancellationToken ct);
}
