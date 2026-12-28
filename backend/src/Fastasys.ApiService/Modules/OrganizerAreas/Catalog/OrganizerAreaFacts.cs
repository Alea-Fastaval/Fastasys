using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.ReadProjections.OrganizerAreas;
using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.OrganizerAreas.Catalog;

internal sealed class OrganizerAreaFacts(FastasysDbContext db) : IOrganizerAreaFacts
{
    public Task<bool> IsActiveAsync(int areaId, CancellationToken ct = default) =>
        db.OrganizerAreas.AnyAsync(area => area.Id == areaId && !area.IsArchived, ct);

    public async Task<IReadOnlyList<OrganizerAreaDto>> ReadActiveAsync(CancellationToken ct) =>
        await db.OrganizerAreas.AsNoTracking().Where(area => !area.IsArchived).OrderBy(area => area.Id)
            .Select(area => new OrganizerAreaDto(area.Id, area.NameDanish, area.NameEnglish)).ToListAsync(ct);

    public async Task<IReadOnlyList<OrganizerAreaFact>> ReadAsync(int[]? areaIds, CancellationToken ct)
    {
        var areas = db.OrganizerAreas.AsNoTracking();
        if (areaIds is not null) areas = areas.Where(area => areaIds.Contains(area.Id));
        return await Facts(areas.OrderBy(area => area.NameDanish)).ToListAsync(ct);
    }

    public Task<OrganizerAreaFact?> FindAsync(int areaId, CancellationToken ct) =>
        Facts(db.OrganizerAreas.AsNoTracking().Where(area => area.Id == areaId)).SingleOrDefaultAsync(ct);

    public async Task<IReadOnlyList<AreaMembership>> ReadMembershipsAsync(int userId, int year, CancellationToken ct) =>
        await db.Set<AreaMembershipReference>().AsNoTracking()
            .Where(row => row.Year == year && row.UserId == userId && !row.IsHagContact)
            .Select(row => new AreaMembership(row.AreaId, row.IsOrganizer)).Distinct().ToListAsync(ct);

    private static IQueryable<OrganizerAreaFact> Facts(IQueryable<OrganizerArea> areas) => areas
        .Select(area => new OrganizerAreaFact(area.Id, area.NameDanish, area.NameEnglish, area.Subcategory, area.IsArchived));
}
