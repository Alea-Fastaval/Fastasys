using Fastasys.Modules.Food.Persistence;
using Fastasys.ApiService.Modules.Food.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Food.Distribution;

public enum PortionOutcome { Ok, NoContent, Invalid, Missing, Conflict }
public record PortionResult(PortionOutcome Outcome, string? Code = null, Guid? Id = null);

internal sealed class PortionOperations(FoodDbContext db) : IPortionOperations
{
    public async Task<IReadOnlyList<FoodParticipantOrder>?> ReadParticipantOrdersAsync(int servingId, int participantId, CancellationToken ct)
    {
        var serving = await FoodOrders.GetServing(db, servingId, ct);
        if (serving is null) return null;
        return await FoodOrders.ForServing(db, serving).Where(item => item.ParticipantId == participantId && item.Quantity > 0)
            .OrderBy(item => item.FoodTypeId)
            .Select(item => new FoodParticipantOrder(item.FoodTypeId, item.Quantity,
                item.Handouts.Count(h => h.UndoneAt == null), item.Offers.Count(o => o.ClosedAt == null)))
            .ToListAsync(ct);
    }

    public async Task<PortionResult> HandOut(int servingId, FoodPortionRequest request, CancellationToken ct)
    {
        if (request.RequestId == Guid.Empty) return new(PortionOutcome.Invalid, "invalidOrder");
        await using var transaction = await FoodOrders.LockServing(db, servingId, ct);
        var serving = await FoodOrders.GetServing(db, servingId, ct);
        if (serving is null) return new(PortionOutcome.Missing, "servingNotFound");

        var existing = await db.FoodHandouts.FindAsync([request.RequestId], ct);
        if (existing is not null)
            return existing.ServingId == servingId && existing.ParticipantId == request.ParticipantId &&
                existing.FoodTypeId == request.FoodTypeId && existing.UndoneAt is null
                ? new(PortionOutcome.Ok, Id: existing.Id)
                : new(PortionOutcome.Conflict, "portionUnavailable");

        var order = await FindOrder(serving, request, ct);
        if (order is null || order.Quantity <= await FoodOrders.AllocatedQuantity(db, order, ct))
            return new(PortionOutcome.Conflict, "portionUnavailable");

        var handout = new FoodHandout { Id = request.RequestId, ServingId = servingId, Order = order, HandedOutAt = DateTime.UtcNow };
        db.FoodHandouts.Add(handout);
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return new(PortionOutcome.Ok, Id: handout.Id);
    }

    public async Task<PortionResult> UndoHandout(int servingId, Guid id, CancellationToken ct)
    {
        await using var transaction = await FoodOrders.LockServing(db, servingId, ct);
        var handout = await db.FoodHandouts.SingleOrDefaultAsync(h => h.ServingId == servingId && h.Id == id, ct);
        if (handout is null) return new(PortionOutcome.Missing, "handoutNotFound");
        handout.UndoneAt ??= DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return new(PortionOutcome.NoContent);
    }

    public async Task<PortionResult> CreateOffer(int servingId, FoodPortionRequest request, CancellationToken ct)
    {
        if (request.RequestId == Guid.Empty) return new(PortionOutcome.Invalid, "invalidOrder");
        await using var transaction = await FoodOrders.LockServing(db, servingId, ct);
        var serving = await FoodOrders.GetServing(db, servingId, ct);
        if (serving is null) return new(PortionOutcome.Missing, "servingNotFound");

        var existing = await db.FoodOffers.FindAsync([request.RequestId], ct);
        if (existing is not null)
            return existing.ServingId == servingId && existing.ParticipantId == request.ParticipantId &&
                existing.FoodTypeId == request.FoodTypeId && existing.ClosedAt is null
                ? new(PortionOutcome.NoContent)
                : new(PortionOutcome.Conflict, "offerClosed");

        var order = await FindOrder(serving, request, ct);
        if (order is null || order.Quantity <= await FoodOrders.AllocatedQuantity(db, order, ct))
            return new(PortionOutcome.Conflict, "portionUnavailable");

        db.FoodOffers.Add(new FoodOffer { Id = request.RequestId, ServingId = servingId, Order = order, OfferedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return new(PortionOutcome.NoContent);
    }

    public async Task<PortionResult> TransferOffer(int servingId, Guid id, FoodTransferRequest request, CancellationToken ct)
    {
        await using var transaction = await FoodOrders.LockServing(db, servingId, ct);
        var offer = await db.FoodOffers.Include(o => o.Order.Participant).SingleOrDefaultAsync(o => o.ServingId == servingId && o.Id == id, ct);
        if (offer is null) return new(PortionOutcome.Missing, "offerNotFound");
        if (offer.ClosedAt is not null) return offer.BuyerId == request.BuyerId ? new(PortionOutcome.NoContent) : new(PortionOutcome.Conflict, "offerClosed");
        if (offer.ParticipantId == request.BuyerId) return new(PortionOutcome.Invalid, "sameParticipant");
        if (offer.Order.Participant.IsAnnulled || offer.Order.Quantity <= 0) return new(PortionOutcome.Conflict, "portionUnavailable");
        if (!await db.Participants.AnyAsync(person => person.Id == request.BuyerId && !person.IsAnnulled, ct))
            return new(PortionOutcome.Missing, "participantNotFound");

        var order = await db.ParticipantFoods.FindAsync([request.BuyerId, offer.FoodTypeId, offer.OrderDate], ct);
        if (order?.Quantity == int.MaxValue) return new(PortionOutcome.Conflict, "invalidOrder");
        if (order is null)
        {
            db.ParticipantFoods.Add(new ParticipantFood
            {
                ParticipantId = request.BuyerId,
                Date = offer.OrderDate,
                FoodTypeId = offer.FoodTypeId,
                Quantity = 1
            });
        }
        else
        {
            order.Quantity++;
        }

        offer.Order.Quantity--;
        offer.BuyerId = request.BuyerId;
        offer.ClosedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return new(PortionOutcome.NoContent);
    }

    public async Task<PortionResult> CancelOffer(int servingId, Guid id, CancellationToken ct)
    {
        await using var transaction = await FoodOrders.LockServing(db, servingId, ct);
        var offer = await db.FoodOffers.SingleOrDefaultAsync(o => o.ServingId == servingId && o.Id == id, ct);
        if (offer is null) return new(PortionOutcome.Missing, "offerNotFound");
        if (offer.BuyerId is not null) return new(PortionOutcome.Conflict, "offerClosed");
        offer.ClosedAt ??= DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return new(PortionOutcome.NoContent);
    }

    private Task<ParticipantFood?> FindOrder(FoodServing serving, FoodPortionRequest request, CancellationToken ct) =>
        FoodOrders.ForServing(db, serving).SingleOrDefaultAsync(o => o.ParticipantId == request.ParticipantId && o.FoodTypeId == request.FoodTypeId, ct);
}
