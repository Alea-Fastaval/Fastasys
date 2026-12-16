using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Security;

internal static class EffectivePrivileges
{
    internal const string SalesOutletView = "sales_outlet_view";
    internal const string SalesOutletEdit = "sales_outlet_edit";
    internal const string AnnualCalendarEdit = "annual_calendar_edit";
    internal const string ClaimType = "privilege";

    internal static async Task<List<string>> ForUserAsync(FastasysDbContext db, User user, CancellationToken ct = default)
    {
        var assigned = user.UserRoles.SelectMany(link => link.Role.RolePrivileges)
            .Select(grant => grant.Privilege.Key).ToHashSet(StringComparer.Ordinal);

        await AddOutletMembershipsAsync(db, user.Id, assigned, ct);
        return assigned.ToList();
    }

    internal static async Task<List<string>> ForSessionAsync(FastasysDbContext db, ClaimsPrincipal principal, CancellationToken ct)
    {
        // These controllers check current database grants. Keep the menu in step without waiting for token expiry.
        var assigned = principal.FindAll(ClaimType).Select(claim => claim.Value)
            .Where(key => key is not (SalesOutletView or SalesOutletEdit or AnnualCalendarEdit)).ToHashSet(StringComparer.Ordinal);
        if (!int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return assigned.ToList();

        var currentGrants = await db.Users.Where(user => user.Id == userId && user.IsActive)
            .SelectMany(user => user.UserRoles).SelectMany(link => link.Role.RolePrivileges)
            .Select(grant => grant.Privilege.Key).Where(key => key == SalesOutletView || key == SalesOutletEdit || key == AnnualCalendarEdit)
            .Distinct().ToListAsync(ct);
        assigned.UnionWith(currentGrants);
        await AddOutletMembershipsAsync(db, userId, assigned, ct);
        return assigned.ToList();
    }

    private static async Task AddOutletMembershipsAsync(FastasysDbContext db, int userId, HashSet<string> assigned, CancellationToken ct)
    {
        // Existing membership implies access to the module, not to outlets the user was not assigned to.
        var memberships = await db.SalesOutletMembers.Where(link => link.UserId == userId && link.User.IsActive && link.Outlet.IsActive)
            .Select(link => link.Role).Distinct().ToListAsync(ct);
        if (memberships.Contains(SalesOutletRole.Viewer) || memberships.Contains(SalesOutletRole.Manager))
            assigned.Add(SalesOutletView);
        if (memberships.Contains(SalesOutletRole.Manager))
            assigned.Add(SalesOutletEdit);
    }
}
