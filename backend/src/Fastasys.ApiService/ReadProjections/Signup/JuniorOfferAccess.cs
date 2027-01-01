using System.Security.Claims;
using Fastasys.ApiService.Data;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.ReadProjections.Signup;

// A valid token alone cannot retain an area leader's offer permission after their role is revoked.
public static class JuniorOfferAccess
{
    public static async Task<int?> CurrentActorAsync(FastasysDbContext db, ClaimsPrincipal? user, CancellationToken ct)
    {
        if (!int.TryParse(user?.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return null;
        return await db.Users.AsNoTracking().AnyAsync(u => u.Id == id && u.IsActive && (
            u.UserRoles.Any(ur => ur.Role.Name == "Admin")
            || (u.UserRoles.Any(ur => ur.Role.RolePrivileges.Any(rp => rp.Privilege.Key == "junior_waitlist_manage"))
                && u.UserRoles.Any(ur => ur.Role.RolePrivileges.Any(rp => rp.Privilege.Key == "participant_view" || rp.Privilege.Key == "participant_edit")))), ct)
            ? id : null;
    }
}
