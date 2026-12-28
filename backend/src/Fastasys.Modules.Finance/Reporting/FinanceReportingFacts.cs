using System.Data.Common;
using Fastasys.ApiService.Modules.Finance.Budgets;
using Fastasys.ApiService.Modules.Finance.Contracts;
using Fastasys.Modules.Finance.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Finance.Reporting;

internal sealed class FinanceReportingFacts(FinanceDbContext db) : IFinanceReportingFacts
{
    public async Task<FinanceSnapshot> ReadAsync(DbTransaction? transaction, int[]? budgetYears, bool includeBookings, CancellationToken ct)
    {
        if (!db.Database.IsRelational()) return await Read(db, budgetYears, includeBookings, ct);
        if (transaction is null)
            throw new InvalidOperationException("Finance reporting requires the host's shared read snapshot.");
        await using var shared = await ModuleDbContexts.EnlistPostgresAsync<FinanceDbContext>(transaction, options => new(options), ct);
        return await Read(shared, budgetYears, includeBookings, ct);
    }

    private static async Task<FinanceSnapshot> Read(FinanceDbContext context, int[]? budgetYears, bool includeBookings, CancellationToken ct)
    {
        var query = context.FestivalBudgets.AsNoTracking().Where(row => row.ApprovedRevision > 0);
        if (budgetYears is not null) query = query.Where(row => budgetYears.Contains(row.Year));
        var budgets = (await query.Include(row => row.Revisions.Where(item => item.Action == "approve" || item.Action == "correct"))
            .ToListAsync(ct)).Select(row => new ApprovedBudgetFact(row.Year, row.ScopeId, BudgetSnapshots.Approved(row))).ToArray();
        if (!includeBookings) return new(budgets, [], new Dictionary<int, int>());
        var booked = await context.FestivalReceiptAllocations.AsNoTracking()
            .Where(item => item.Receipt.PostedAtUtc.HasValue && !item.Receipt.VoidedAtUtc.HasValue)
            .GroupBy(item => new { item.Receipt.Year, item.ScopeId, item.BudgetLineId, item.Post })
            .Select(group => new BookedAllocationFact(group.Key.Year, group.Key.ScopeId, group.Key.BudgetLineId, group.Key.Post, group.Sum(item => item.Amount)))
            .ToArrayAsync(ct);
        var counts = await context.FestivalReceipts.AsNoTracking().Where(row => row.PostedAtUtc.HasValue && !row.VoidedAtUtc.HasValue)
            .GroupBy(row => row.Year).Select(group => new { Year = group.Key, Count = group.Count() }).ToDictionaryAsync(row => row.Year, row => row.Count, ct);
        return new(budgets, booked, counts);
    }
}
