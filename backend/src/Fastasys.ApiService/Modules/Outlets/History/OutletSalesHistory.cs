using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Outlets.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Outlets.History;

internal sealed class OutletSalesHistory(FastasysDbContext db) : IOutletAccountingFacts, IOutletSalesHistory
{
    public async Task<IReadOnlyList<OutletAccountingFact>> ReadAsync(CancellationToken ct) =>
        await db.Sales.AsNoTracking()
            .GroupBy(s => new { Outlet = s.Product.Outlet.Name, Product = s.Product.Name })
            .Select(g => new OutletAccountingFact(g.Key.Outlet, g.Key.Product, g.Sum(s => s.Quantity), g.Sum(s => s.TotalAmount)))
            .ToListAsync(ct);

    // Stage only: the existing year reset owns the atomic commit alongside participant removal.
    public async Task StageDetachParticipantLinksAsync(CancellationToken ct)
    {
        foreach (var sale in await db.Sales.Where(sale => sale.ParticipantId != null).ToListAsync(ct))
            sale.ParticipantId = null;
    }
}
