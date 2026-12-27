using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Outlets.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Outlets.Membership;

internal sealed class OutletMembershipFacts(FastasysDbContext db) : IOutletMembershipFacts
{
    public async Task<OutletMembershipAccess> ReadActiveAsync(int userId, CancellationToken ct)
    {
        var roles = await db.SalesOutletMembers.Where(link => link.UserId == userId && link.User.IsActive && link.Outlet.IsActive)
            .Select(link => link.Role).Distinct().ToListAsync(ct);
        var manager = roles.Contains(SalesOutletRole.Manager);
        return new(roles.Contains(SalesOutletRole.Viewer) || manager, manager);
    }
}
