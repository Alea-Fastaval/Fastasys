using Fastasys.ApiService.Modules.Finance.Contracts;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.OrganizerAreas.Catalog;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.ReadProjections.OrganizerAreas;

internal sealed class AreaUsageFacts(FastasysDbContext db, IFinanceAreaBudgetFacts finance) : IAreaUsageFacts
{
    public async Task<AreaUsage> ReadAsync(int year, CancellationToken ct)
    {
        var budgets = (await finance.ReadYearAsync(year, ct)).ToDictionary(row => row.ScopeId, row => new AreaBudgetState(row.Stage, row.ApprovedRevision));
        var budgetAreas = await finance.ReadAreaIdsAsync(ct);
        var participants = await db.Participants.AsNoTracking().Where(row => row.OrganizerAreaId.HasValue)
            .Select(row => row.OrganizerAreaId!.Value).Distinct().ToListAsync(ct);
        return new(budgets, budgetAreas, participants.ToHashSet());
    }

    public async Task<bool> HasBudgetOrParticipantsAsync(int areaId, CancellationToken ct) =>
        await finance.HasBudgetAsync(areaId, ct)
            || await db.Participants.AnyAsync(row => row.OrganizerAreaId == areaId, ct);
}
