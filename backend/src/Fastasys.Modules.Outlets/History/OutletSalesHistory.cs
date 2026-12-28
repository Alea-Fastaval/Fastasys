using Fastasys.Modules.Outlets.Persistence;
using System.Data.Common;
using Fastasys.ApiService.Modules.Outlets.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Outlets.History;

internal sealed class OutletSalesHistory(OutletsDbContext db) : IOutletAccountingFacts, IOutletSalesHistory
{
    public async Task<IReadOnlyList<OutletAccountingFact>> ReadAsync(CancellationToken ct) =>
        await db.Sales.AsNoTracking()
            .GroupBy(s => new { Outlet = s.Product.Outlet.Name, Product = s.Product.Name })
            .Select(g => new OutletAccountingFact(g.Key.Outlet, g.Key.Product, g.Sum(s => s.Quantity), g.Sum(s => s.TotalAmount)))
            .ToListAsync(ct);

    // Relational reset owns the transaction; this context never commits it.
    public async Task DetachParticipantLinksAsync(DbTransaction? transaction, CancellationToken ct)
    {
        if (db.Database.IsRelational())
        {
            if (transaction?.Connection is not { } connection)
                throw new InvalidOperationException("Sales detachment requires the shared reset transaction.");
            var options = new DbContextOptionsBuilder<OutletsDbContext>().UseNpgsql(connection).Options;
            await using var shared = new OutletsDbContext(options);
            await shared.Database.UseTransactionAsync(transaction, ct);
            await shared.Sales.Where(sale => sale.ParticipantId != null)
                .ExecuteUpdateAsync(set => set.SetProperty(sale => sale.ParticipantId, (int?)null), ct);
            return;
        }
        foreach (var sale in await db.Sales.Where(sale => sale.ParticipantId != null).ToListAsync(ct))
            sale.ParticipantId = null;
        await db.SaveChangesAsync(ct);
    }
}
