using Fastasys.Modules.Finance.Persistence;
using Fastasys.ApiService.Modules.Finance.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Finance.Budgets;

internal sealed class FinanceAreaBudgetFacts(FinanceDbContext db) : IFinanceAreaBudgetFacts
{
    public async Task<IReadOnlyList<AreaBudgetFact>> ReadYearAsync(int year, CancellationToken ct) =>
        await db.FestivalBudgets.AsNoTracking().Where(row => row.Year == year && row.AreaId != null)
            .Select(row => new AreaBudgetFact(row.ScopeId, row.Stage, row.ApprovedRevision)).ToListAsync(ct);

    public async Task<IReadOnlySet<int>> ReadAreaIdsAsync(CancellationToken ct) =>
        (await db.FestivalBudgets.AsNoTracking().Where(row => row.AreaId != null).Select(row => row.ScopeId).Distinct().ToListAsync(ct)).ToHashSet();

    public Task<bool> HasBudgetAsync(int areaId, CancellationToken ct) =>
        db.FestivalBudgets.AnyAsync(row => row.ScopeId == areaId, ct);
}
