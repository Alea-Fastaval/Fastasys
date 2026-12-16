using System.Security.Claims;
using Fastasys.ApiService.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Security;

public sealed class RequireActiveAdminFilter(FastasysDbContext db) : IAsyncAuthorizationFilter
{
    public const string Role = "Admin";

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        // The controller also authorizes the signed Admin claim. Its access token may predate a role or account
        // change, so sensitive administration must check that the user is still an active system administrator.
        var principal = context.HttpContext.User;
        if (
            !int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
            || !await IsActiveAdminAsync(db, userId, context.HttpContext.RequestAborted)
        )
        {
            context.Result = new ForbidResult();
        }
    }

    internal static Task<bool> IsActiveAdminAsync(FastasysDbContext db, int userId, CancellationToken cancellationToken) =>
        db.Users.AnyAsync(
            user => user.Id == userId && user.IsActive && user.UserRoles.Any(assignment => assignment.Role.Name == Role),
            cancellationToken
        );
}
