using System.Security.Claims;
using Fastasys.ApiService.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Security;

// A signed token remains valid cryptographically after its account is removed or
// deactivated. Check the current account for authenticated staff API requests,
// including endpoints that otherwise only require a signed token.
public sealed class ActiveStaffAccountMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, FastasysDbContext db)
    {
        var endpoint = context.GetEndpoint();
        if (context.User.Identity?.IsAuthenticated == true
            && endpoint?.Metadata.GetMetadata<IAllowAnonymous>() is null
            && endpoint?.Metadata.GetOrderedMetadata<IAuthorizeData>().Count > 0
            && (!int.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
                || !await db.Users.AnyAsync(u => u.Id == id && u.IsActive, context.RequestAborted)))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        await next(context);
    }
}
