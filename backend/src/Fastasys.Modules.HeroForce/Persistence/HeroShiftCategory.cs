using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.HeroForce.Persistence;

internal static class HeroShiftCategory
{
    internal static async Task<HeroForceCategory?> FindOrCreateAsync(HeroDbContext db, int categoryId, CancellationToken ct)
    {
        var taskCategory = await db.HeroTaskCategories.FindAsync([categoryId], ct);
        if (taskCategory is null) return null;
        return await db.HeroForceCategories.SingleOrDefaultAsync(row => row.AvailabilityCategoryId == categoryId, ct)
            ?? new HeroForceCategory { Name = taskCategory.NameDanish, AvailabilityCategory = taskCategory, ColorHex = "#3f51b5" };
    }
}
