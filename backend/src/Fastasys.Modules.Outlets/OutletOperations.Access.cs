using Fastasys.ApiService.Modules.Outlets;
using Fastasys.ApiService.Modules.Outlets.Contracts;
using Fastasys.ApiService.Modules.Outlets.Domain;
using Fastasys.Modules.Outlets.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Fastasys.Modules.Outlets;

internal sealed partial class OutletOperations
{
    private IQueryable<SalesOutlet> VisibleOutlets(OutletActor actor) =>
        _db.SalesOutlets.AsNoTracking()
            .Where(outlet => actor.IsAdmin || (outlet.IsActive && outlet.Members.Any(link => link.UserId == actor.Id)));

    private static IQueryable<SalesOutletDto> ProjectOutlets(IQueryable<SalesOutlet> outlets, OutletActor actor) =>
        outlets.Select(outlet => new SalesOutletDto(outlet.Id, outlet.Name, outlet.Description, outlet.IsActive,
            outlet.IsActive && (actor.IsAdmin || outlet.Members.Any(link =>
                link.UserId == actor.Id && link.Role == SalesOutletRole.Manager)),
            actor.IsAdmin));

    private Task<bool> OutletExists(int id, CancellationToken ct) => _db.SalesOutlets.AnyAsync(outlet => outlet.Id == id, ct);

    private Task<Product?> ScopedProduct(int outletId, int productId, CancellationToken ct) =>
        _db.Products.SingleOrDefaultAsync(product => product.Id == productId && product.OutletId == outletId, ct);

    private Task<bool> SaveUnique(CancellationToken ct) =>
        _db.TrySaveOptimisticAsync(ct, uniqueViolationIsConflict: true);
}
