using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Wear.Contracts;
using Fastasys.ApiService.Modules.Wear.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Wear.Orders;

internal sealed class WearOrderFacts(FastasysDbContext db) : IWearOrderFacts
{
    public async Task<IReadOnlyList<WearOrderFact>> ReadOrdersAsync(int participantId) =>
        (await WearOrderLoader.LoadAsync(db.ParticipantWearOrders.Where(o => o.ParticipantId == participantId)))
            .Select(o => new WearOrderFact(o.Amount, o.Name, o.Size, o.UnitPrice, o.IsReceived)).ToList();

    public async Task<decimal> ReadChargeAsync(int participantId) =>
        WearPriceRules.Total(await db.ParticipantWearOrders.AsNoTracking().Where(o => o.ParticipantId == participantId)
            .Select(o => new WearOrderPrice(o.WearPrice.Price, o.Amount)).ToListAsync());

    public async Task<IReadOnlyList<WearAccountingFact>> ReadAccountingAsync(CancellationToken ct) =>
        await db.ParticipantWearOrders.AsNoTracking().Where(o => !o.Participant.IsAnnulled)
            .GroupBy(o => new { o.WearPrice.WearType.NameDanish, o.WearPrice.WearType.NameEnglish, Category = o.WearPrice.ParticipantCategory.Name })
            .Select(g => new WearAccountingFact(g.Key.NameDanish, g.Key.NameEnglish, g.Key.Category, g.Sum(o => o.Amount), g.Sum(o => (decimal)o.WearPrice.Price * o.Amount))).ToListAsync(ct);

    public async Task<IReadOnlyList<WearParticipantCharge>> ReadActiveChargesAsync(CancellationToken ct) =>
        await db.ParticipantWearOrders.AsNoTracking().Where(o => !o.Participant.IsAnnulled).GroupBy(o => o.ParticipantId)
            .Select(g => new WearParticipantCharge(g.Key, g.Sum(o => (decimal)o.WearPrice.Price * o.Amount))).ToListAsync(ct);
}
