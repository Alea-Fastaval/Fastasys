using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.OrganizerAreas.Catalog;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.ReadProjections.OrganizerAreas;

internal sealed class AreaUsageFacts(FastasysDbContext db) : IAreaUsageFacts
{
    public async Task<AreaUsage> ReadAsync(int year, CancellationToken ct)
    {
        var budgets = await db.FestivalBudgets.AsNoTracking().Where(row => row.Year == year && row.AreaId != null)
            .Select(row => new { row.ScopeId, State = new AreaBudgetState(row.Stage, row.ApprovedRevision) }).ToDictionaryAsync(row => row.ScopeId, row => row.State, ct);
        var budgetAreas = await db.FestivalBudgets.AsNoTracking().Where(row => row.AreaId != null)
            .Select(row => row.ScopeId).Distinct().ToListAsync(ct);
        var participants = await db.Participants.AsNoTracking().Where(row => row.OrganizerAreaId.HasValue)
            .Select(row => row.OrganizerAreaId!.Value).Distinct().ToListAsync(ct);
        return new(budgets, budgetAreas.ToHashSet(), participants.ToHashSet());
    }

    public async Task<bool> HasBudgetOrParticipantsAsync(int areaId, CancellationToken ct) =>
        await db.FestivalBudgets.AnyAsync(row => row.ScopeId == areaId, ct)
            || await db.Participants.AnyAsync(row => row.OrganizerAreaId == areaId, ct);
}
