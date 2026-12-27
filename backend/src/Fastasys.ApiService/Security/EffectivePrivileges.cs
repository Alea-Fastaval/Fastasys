using Fastasys.ApiService.Modules.Outlets.Contracts;
using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Security;

internal static class EffectivePrivileges
{
    internal const string AnnualCalendarEdit = "annual_calendar_edit";
    internal const string ClaimType = "privilege";

    internal static async Task<List<string>> ForUserAsync(IOutletMembershipFacts outlets, User user, CancellationToken ct = default)
    {
        var assigned = user.UserRoles.SelectMany(link => link.Role.RolePrivileges)
            .Select(grant => grant.Privilege.Key).ToHashSet(StringComparer.Ordinal);

        await AddOutletMembershipsAsync(outlets, user.Id, assigned, ct);
        return assigned.ToList();
    }

    internal static async Task<List<string>> ForSessionAsync(FastasysDbContext db, IOutletMembershipFacts outlets, ClaimsPrincipal principal, CancellationToken ct)
    {
        // These controllers check current database grants. Keep the menu in step without waiting for token expiry.
        var assigned = principal.FindAll(ClaimType).Select(claim => claim.Value)
            .Where(key => key is not (OutletPrivileges.View or OutletPrivileges.Edit or AnnualCalendarEdit)).ToHashSet(StringComparer.Ordinal);
        if (!int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return assigned.ToList();

        var currentGrants = await db.Users.Where(user => user.Id == userId && user.IsActive)
            .SelectMany(user => user.UserRoles).SelectMany(link => link.Role.RolePrivileges)
            .Select(grant => grant.Privilege.Key).Where(key => key == OutletPrivileges.View || key == OutletPrivileges.Edit || key == AnnualCalendarEdit)
            .Distinct().ToListAsync(ct);
        assigned.UnionWith(currentGrants);
        await AddOutletMembershipsAsync(outlets, userId, assigned, ct);
        return assigned.ToList();
    }

    private static async Task AddOutletMembershipsAsync(IOutletMembershipFacts outlets, int userId, HashSet<string> assigned, CancellationToken ct)
    {
        // Existing membership implies access to the module, not to outlets the user was not assigned to.
        var membership = await outlets.ReadActiveAsync(userId, ct);
        if (membership.CanView) assigned.Add(OutletPrivileges.View);
        if (membership.CanManage) assigned.Add(OutletPrivileges.Edit);
    }
}
