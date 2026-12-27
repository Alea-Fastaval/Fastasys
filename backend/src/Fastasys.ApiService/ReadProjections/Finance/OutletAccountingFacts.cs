using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Finance.Reporting;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.ReadProjections.Finance;

internal sealed class OutletAccountingFacts(FastasysDbContext db) : IOutletAccountingFacts
{
    public async Task<IReadOnlyList<OutletAccountingFact>> ReadAsync(CancellationToken ct) =>
        await db.Sales.AsNoTracking()
            .GroupBy(s => new { Outlet = s.Product.Outlet.Name, Product = s.Product.Name })
            .Select(g => new OutletAccountingFact(g.Key.Outlet, g.Key.Product, g.Sum(s => s.Quantity), g.Sum(s => s.TotalAmount)))
            .ToListAsync(ct);
}
