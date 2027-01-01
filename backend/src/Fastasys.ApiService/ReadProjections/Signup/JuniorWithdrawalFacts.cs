using Fastasys.ApiService.Data;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.ReadProjections.Signup;

// Composition-owned fulfillment facts keep Signup independent of activity and HeroForce internals.
internal static class JuniorWithdrawalFacts
{
    internal static async Task<bool> FulfilledAsync(FastasysDbContext db, int id, CancellationToken ct) =>
        await db.ParticipantWearOrders.AsNoTracking().AnyAsync(w => w.ParticipantId == id && w.IsReceived, ct)
        || await db.FoodHandouts.AsNoTracking().AnyAsync(h => h.ParticipantId == id && h.UndoneAt == null, ct)
        || await db.FoodOffers.AsNoTracking().AnyAsync(o => o.ParticipantId == id && (o.ClosedAt == null || o.BuyerId != null), ct)
        || await db.RunSeats.AsNoTracking().AnyAsync(seat => seat.ParticipantId == id, ct)
        || await db.HeroForceShiftParticipants.AsNoTracking().AnyAsync(shift => shift.ParticipantId == id, ct);
}
