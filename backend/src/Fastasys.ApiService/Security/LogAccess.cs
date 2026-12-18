using System.Security.Claims;
using Fastasys.ApiService.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Security;

public sealed record LogAccess(string Privilege) : IAuthorizationRequirement;

public sealed class LogAccessHandler(FastasysDbContext db) : AuthorizationHandler<LogAccess>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, LogAccess requirement)
    {
        if (!int.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return;

        var ct = (context.Resource as HttpContext)?.RequestAborted ?? CancellationToken.None;
        // Don't rely on the role or rights in an older JWT for either log.
        if (
            await db.Users.AnyAsync(
                user =>
                    user.Id == userId
                    && user.IsActive
                    && user.UserRoles.Any(assignment =>
                        assignment.Role.Name == RequireActiveAdminFilter.Role
                        || assignment.Role.RolePrivileges.Any(grant => grant.Privilege.Key == requirement.Privilege)
                    ),
                ct
            )
        )
            context.Succeed(requirement);
    }
}
