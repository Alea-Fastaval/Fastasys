using System.Data.Common;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Wear.Contracts;
using Fastasys.ApiService.Modules.Wear.Distribution;
using Fastasys.ApiService.Modules.Wear.Orders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Tests;

// Keep fixture-only staging in the same InMemory graph. The matching and handout checks are shared
// with the production module; real transaction/rollback and concurrency cases use PostgreSQL.
internal sealed class InMemoryWearWrites(FastasysDbContext db) : IWearSignupWrites, IWearHandoutWrites, IWearOrderEditor
{
    public Task<bool> LockForReviewAsync(int? participantId, int[] selectedWearTypeIds, DbTransaction transaction, CancellationToken ct) => Task.FromResult(true);

    public Task WriteReviewedOrdersAsync(int participantId, IReadOnlyCollection<int> reviewedIds, IReadOnlyList<PlannedWearOrder> wanted, DbTransaction? transaction, CancellationToken ct)
    {
        var current = db.ParticipantWearOrders.Local.Where(row => row.ParticipantId == participantId && reviewedIds.Contains(row.Id)).ToList();
        if (current.Count != reviewedIds.Distinct().Count()) throw new InvalidOperationException("Reviewed wear rows must be loaded in the caller's scope.");
        var plan = ReviewedWearChanges.Plan(current.Select(row => new ReviewedWearRow(row.Id, row.WearPriceId, row.Amount, row.Attributes.Select(a => a.AttributeId).ToArray(), row.IsReceived)), wanted);
        db.ParticipantWearOrders.RemoveRange(current.Where(row => plan.Removed.Contains(row.Id)));
        foreach (var planned in plan.Added)
        {
            var order = new ParticipantWearOrder { ParticipantId = participantId, WearPriceId = planned.WearPriceId, Amount = planned.Amount };
            foreach (var id in planned.AttributeIds.Distinct()) order.Attributes.Add(new ParticipantWearOrderAttribute { AttributeId = id });
            db.ParticipantWearOrders.Add(order);
        }
        return Task.CompletedTask;
    }

    public Task RemoveAsync(int participantId, DbTransaction? transaction, CancellationToken ct)
    {
        db.ParticipantWearOrders.RemoveRange(db.ParticipantWearOrders.Where(row => row.ParticipantId == participantId));
        return Task.CompletedTask;
    }

    public async Task<WearDeliveryResult> ChangeAsync(int participantId, bool received, DbTransaction? transaction)
    {
        var orders = await db.ParticipantWearOrders.Where(o => o.ParticipantId == participantId).OrderBy(o => o.Id).ToListAsync();
        var status = WearDeliveryRules.Check(orders.Select(o => o.IsReceived).ToArray(), received);
        if (status != WearDeliveryStatus.Saved) return new(status, []);
        foreach (var order in orders) order.IsReceived = received;
        await db.SaveChangesAsync();
        return new(status, orders.Select(o => o.Id).ToArray());
    }

    public async Task<int?> SetReceivedAsync(int id, bool received)
    {
        var order = await db.ParticipantWearOrders.FindAsync(id);
        if (order is null) return null;
        order.IsReceived = received;
        await db.SaveChangesAsync();
        return order.ParticipantId;
    }

    internal static void Register(IServiceCollection services) => services.AddScoped<IWearSignupWrites, InMemoryWearWrites>()
        .AddScoped<IWearHandoutWrites, InMemoryWearWrites>().AddScoped<IWearOrderEditor, InMemoryWearWrites>();
}
