using Fastasys.ApiService.Modules.Outlets.Contracts;
using Fastasys.ApiService.Modules.Activities.Programme;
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
            .Where(key => key is not (OutletPrivileges.View or OutletPrivileges.Edit or AnnualCalendarEdit or ProgrammeAuthentication.PublishPrivilege) && !ActivityAccess.IsActivityKey(key)).ToHashSet(StringComparer.Ordinal);
        if (!int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return assigned.ToList();

        var currentGrants = await db.Users.Where(user => user.Id == userId && user.IsActive)
            .SelectMany(user => user.UserRoles).SelectMany(link => link.Role.RolePrivileges)
            .Select(grant => grant.Privilege.Key)
            .Distinct().ToListAsync(ct);
        assigned.UnionWith(currentGrants.Where(key => key is OutletPrivileges.View or OutletPrivileges.Edit or AnnualCalendarEdit or ProgrammeAuthentication.PublishPrivilege || ActivityAccess.IsActivityKey(key)));
        await AddOutletMembershipsAsync(outlets, userId, assigned, ct);
        return assigned.ToList();
    }

    internal sealed record CalendarEditorAccess(bool IsAdmin, bool CanEdit);

    // Check the current role and account, not only the claimed privilege, for calendar changes.
    internal static async Task<CalendarEditorAccess?> ReadCalendarEditorAccessAsync(FastasysDbContext db, ClaimsPrincipal principal, CancellationToken ct)
    {
        if (!int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return null;
        var access = await db.Users.AsNoTracking().Where(user => user.Id == userId && user.IsActive)
            .Select(user => new CalendarEditorAccess(
                user.UserRoles.Any(link => link.Role.Name == RequireActiveAdminFilter.Role),
                user.UserRoles.SelectMany(link => link.Role.RolePrivileges)
                    .Any(grant => grant.Privilege.Key == AnnualCalendarEdit)
            )).SingleOrDefaultAsync(ct);
        if (access is null) return null;
        var isAdmin = access.IsAdmin && principal.IsInRole(RequireActiveAdminFilter.Role);
        return isAdmin || access.CanEdit ? access with { IsAdmin = isAdmin } : null;
    }

    private static async Task AddOutletMembershipsAsync(IOutletMembershipFacts outlets, int userId, HashSet<string> assigned, CancellationToken ct)
    {
        // Existing membership implies access to the module, not to outlets the user was not assigned to.
        var membership = await outlets.ReadActiveAsync(userId, ct);
        if (membership.CanView) assigned.Add(OutletPrivileges.View);
        if (membership.CanManage) assigned.Add(OutletPrivileges.Edit);
    }
}
