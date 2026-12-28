using Fastasys.Modules.Outlets.Persistence;
using Fastasys.ApiService.Modules.Outlets.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Outlets.Membership;

internal sealed class OutletMembershipFacts(OutletsDbContext db, IOutletUsers users) : IOutletMembershipFacts
{
    public async Task<OutletMembershipAccess> ReadActiveAsync(int userId, CancellationToken ct)
    {
        if (!await users.IsActiveAsync(userId, ct)) return new(false, false);
        var roles = await db.SalesOutletMembers.Where(link => link.UserId == userId && link.Outlet.IsActive)
            .Select(link => link.Role).Distinct().ToListAsync(ct);
        var manager = roles.Contains(SalesOutletRole.Manager);
        return new(roles.Contains(SalesOutletRole.Viewer) || manager, manager);
    }
}
