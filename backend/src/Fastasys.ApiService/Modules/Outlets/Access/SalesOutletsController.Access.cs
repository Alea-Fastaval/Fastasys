using Fastasys.ApiService.Modules.Outlets.Contracts;
using System.Security.Claims;
using Fastasys.ApiService.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Outlets;

public partial class SalesOutletsController
{
    private Task<OutletActor?> CurrentActor(CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return Task.FromResult<OutletActor?>(null);
        // Membership and administrator state are checked in the database on every request.
        // Changes take effect independently of the lifetime of the user's existing token.
        return _db.Users.AsNoTracking().Where(user => user.Id == id && user.IsActive)
            .Select(user => new OutletActor(
                user.Id,
                user.UserRoles.Any(link => link.Role.Name == RequireActiveAdminFilter.Role),
                user.UserRoles.SelectMany(link => link.Role.RolePrivileges).Any(grant =>
                    grant.Privilege.Key == OutletPrivileges.View ||
                    grant.Privilege.Key == OutletPrivileges.Edit)
            )).SingleOrDefaultAsync(ct);
    }

    private ActionResult Map<T>(OutletResult<T> result) => result.Status switch
    {
        OutletStatus.Ok => Ok(result.Value),
        OutletStatus.Forbidden => Forbid(),
        OutletStatus.NotFound => NotFound(),
        OutletStatus.Invalid => BadRequest(new { code = result.Code }),
        OutletStatus.Conflict => Conflict(new { code = result.Code }),
        OutletStatus.NoContent => NoContent(),
        _ => throw new InvalidOperationException("Unknown outlet outcome")
    };
}
