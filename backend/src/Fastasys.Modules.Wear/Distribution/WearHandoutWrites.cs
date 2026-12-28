using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Data.Common;
using Fastasys.Modules.Wear.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Wear.Distribution;

public enum WearDeliveryStatus { Saved, Empty, AlreadyReceived, NotReceived }
public record WearDeliveryResult(WearDeliveryStatus Status, int[] OrderIds);

public interface IWearHandoutWrites
{
    Task<WearDeliveryResult> ChangeAsync(int participantId, bool received, DbTransaction? transaction);
}

public interface IWearOrderEditor
{
    Task<int?> SetReceivedAsync(int id, bool received);
}

internal static class WearDeliveryRules
{
    internal static WearDeliveryStatus Check(bool[] states, bool received) => states.Length == 0 ? WearDeliveryStatus.Empty
        : received && states.Any(state => state) ? WearDeliveryStatus.AlreadyReceived
        : !received && states.Any(state => !state) ? WearDeliveryStatus.NotReceived
        : WearDeliveryStatus.Saved;
}

internal sealed class WearHandoutWrites(IEnumerable<IInterceptor> interceptors) : IWearHandoutWrites
{
    public async Task<WearDeliveryResult> ChangeAsync(int participantId, bool received, DbTransaction? transaction)
    {
        if (transaction is null) throw new InvalidOperationException("Wear handout requires the shared serializable transaction.");
        await using var shared = await ModuleDbContexts.EnlistPostgresAsync<WearDbContext>(transaction, options => new(new DbContextOptionsBuilder<WearDbContext>(options).AddInterceptors(interceptors).Options), default);
        var orders = await shared.ParticipantWearOrders.Where(o => o.ParticipantId == participantId).OrderBy(o => o.Id).ToListAsync();
        var status = WearDeliveryRules.Check(orders.Select(o => o.IsReceived).ToArray(), received);
        if (status != WearDeliveryStatus.Saved) return new(status, []);
        foreach (var order in orders) order.IsReceived = received;
        await shared.SaveChangesAsync();
        return new(status, orders.Select(o => o.Id).ToArray());
    }
}

internal sealed class WearOrderEditor(WearDbContext db) : IWearOrderEditor
{
    public async Task<int?> SetReceivedAsync(int id, bool received)
    {
        var order = await db.ParticipantWearOrders.FindAsync(id);
        if (order is null) return null;
        order.IsReceived = received;
        await db.SaveChangesAsync();
        return order.ParticipantId;
    }
}
