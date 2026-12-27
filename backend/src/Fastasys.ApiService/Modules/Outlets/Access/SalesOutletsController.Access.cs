using Fastasys.ApiService.Modules.Outlets.Contracts;
using System.Security.Claims;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Security;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Modules.Outlets;

public partial class SalesOutletsController
{
    private IQueryable<SalesOutlet> VisibleOutlets(Actor actor) =>
        _db.SalesOutlets.AsNoTracking()
            .Where(outlet => actor.IsAdmin || (outlet.IsActive && outlet.Members.Any(link => link.UserId == actor.Id)));

    private static IQueryable<SalesOutletDto> ProjectOutlets(IQueryable<SalesOutlet> outlets, Actor actor) =>
        outlets.Select(outlet => new SalesOutletDto(outlet.Id, outlet.Name, outlet.Description, outlet.IsActive,
            outlet.IsActive && (actor.IsAdmin || outlet.Members.Any(link =>
                link.UserId == actor.Id && link.Role == SalesOutletRole.Manager)),
            actor.IsAdmin));

    private Task<bool> OutletExists(int id, CancellationToken ct) => _db.SalesOutlets.AnyAsync(outlet => outlet.Id == id, ct);

    private Task<Product?> ScopedProduct(int outletId, int productId, CancellationToken ct) =>
        _db.Products.SingleOrDefaultAsync(product => product.Id == productId && product.OutletId == outletId, ct);

    private sealed record Actor(int Id, bool IsAdmin, bool HasModuleGrant);

    private Task<Actor?> CurrentActor(CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return Task.FromResult<Actor?>(null);
        // Membership and administrator state are checked in the database on every request.
        // Changes take effect independently of the lifetime of the user's existing token.
        return _db.Users.AsNoTracking().Where(user => user.Id == id && user.IsActive)
            .Select(user => new Actor(
                user.Id,
                user.UserRoles.Any(link => link.Role.Name == RequireActiveAdminFilter.Role),
                user.UserRoles.SelectMany(link => link.Role.RolePrivileges).Any(grant =>
                    grant.Privilege.Key == OutletPrivileges.View ||
                    grant.Privilege.Key == OutletPrivileges.Edit)
            )).SingleOrDefaultAsync(ct);
    }

    private async Task<bool> SaveUnique(CancellationToken ct)
    {
        try
        {
            await _db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return false;
        }
    }
}
