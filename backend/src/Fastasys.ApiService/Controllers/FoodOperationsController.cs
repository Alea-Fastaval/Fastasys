using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Controllers;

public record FoodPortionRequest(Guid RequestId, int ParticipantId, int FoodTypeId);
public record FoodTransferRequest(int BuyerId);
public record FoodParticipantDto(int Id, string Name, IReadOnlyList<FoodParticipantOrder> Orders);
public record FoodParticipantOrder(int FoodTypeId, int Ordered, int HandedOut, int Offered)
{
    public int Remaining => Ordered - HandedOut - Offered;
}

public record FoodOfferDto(Guid Id, int ParticipantId, string ParticipantName, int FoodTypeId);

[ApiController]
[Route("api/food/servings/{servingId:int}")]
public class FoodOperationsController(FastasysDbContext db) : ControllerBase
{
    [HttpGet("participants/{lookup}")]
    [Authorize(Policy = "FoodParticipantLookup")]
    public async Task<ActionResult<FoodParticipantDto>> GetParticipant(int servingId, string lookup, CancellationToken ct)
    {
        var serving = await FoodOrders.GetServing(db, servingId, ct);
        if (serving is null) return NotFound(new { code = "servingNotFound" });

        var number = ParticipantBadge.IdFromBarcode(lookup, serving.Date.Year) ??
            (int.TryParse(lookup, out var participantId) ? participantId : 0);
        if (number is <= 0 or > int.MaxValue) return NotFound(new { code = "participantNotFound" });
        var participant = await db.Participants.AsNoTracking().SingleOrDefaultAsync(p => p.Id == number && !p.IsAnnulled, ct);
        if (participant is null) return NotFound(new { code = "participantNotFound" });

        var orders = await FoodOrders.ForServing(db, serving)
            .Where(item => item.ParticipantId == number && item.Quantity > 0)
            .OrderBy(item => item.FoodTypeId)
            .Select(item => new FoodParticipantOrder(item.FoodTypeId, item.Quantity,
                item.Handouts.Count(h => h.UndoneAt == null), item.Offers.Count(o => o.ClosedAt == null)))
            .ToListAsync(ct);
        return new FoodParticipantDto(participant.Id, participant.DisplayName(), orders);
    }

    [HttpPost("handouts")]
    [Authorize(Policy = "FoodDistribution")]
    public async Task<IActionResult> HandOut(int servingId, FoodPortionRequest request, CancellationToken ct)
    {
        if (request.RequestId == Guid.Empty) return BadRequest(new { code = "invalidOrder" });
        await using var transaction = await FoodOrders.LockServing(db, servingId, ct);
        var serving = await FoodOrders.GetServing(db, servingId, ct);
        if (serving is null) return NotFound(new { code = "servingNotFound" });

        var existing = await db.FoodHandouts.FindAsync([request.RequestId], ct);
        if (existing is not null)
            return existing.ServingId == servingId && existing.ParticipantId == request.ParticipantId &&
                existing.FoodTypeId == request.FoodTypeId && existing.UndoneAt is null
                ? Ok(new { id = existing.Id })
                : Conflict(new { code = "portionUnavailable" });

        var order = await FindOrder(serving, request, ct);
        if (order is null || order.Quantity <= await FoodOrders.AllocatedQuantity(db, order, ct))
            return Conflict(new { code = "portionUnavailable" });

        var handout = new FoodHandout { Id = request.RequestId, ServingId = servingId, Order = order, HandedOutAt = DateTime.UtcNow };
        db.FoodHandouts.Add(handout);
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return Ok(new { id = handout.Id });
    }

    [HttpPut("handouts/{id:guid}/undo")]
    [Authorize(Policy = "FoodDistribution")]
    public async Task<IActionResult> UndoHandout(int servingId, Guid id, CancellationToken ct)
    {
        await using var transaction = await FoodOrders.LockServing(db, servingId, ct);
        var handout = await db.FoodHandouts.SingleOrDefaultAsync(h => h.ServingId == servingId && h.Id == id, ct);
        if (handout is null) return NotFound(new { code = "handoutNotFound" });
        handout.UndoneAt ??= DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return NoContent();
    }

    [HttpGet("offers")]
    [Authorize(Policy = "FoodMarketplaceView")]
    public async Task<IReadOnlyList<FoodOfferDto>> GetOffers(int servingId, CancellationToken ct)
    {
        var offers = await db.FoodOffers.AsNoTracking().Include(offer => offer.Order.Participant)
            .Where(o => o.ServingId == servingId && o.ClosedAt == null && !o.Order.Participant.IsAnnulled)
            .OrderBy(o => o.OfferedAt).ToListAsync(ct);
        return offers.Select(o => new FoodOfferDto(o.Id, o.ParticipantId, o.Order.Participant.DisplayName(), o.FoodTypeId)).ToArray();
    }

    [HttpPost("offers")]
    [Authorize(Policy = "FoodMarketplace")]
    public async Task<IActionResult> CreateOffer(int servingId, FoodPortionRequest request, CancellationToken ct)
    {
        if (request.RequestId == Guid.Empty) return BadRequest(new { code = "invalidOrder" });
        await using var transaction = await FoodOrders.LockServing(db, servingId, ct);
        var serving = await FoodOrders.GetServing(db, servingId, ct);
        if (serving is null) return NotFound(new { code = "servingNotFound" });

        var existing = await db.FoodOffers.FindAsync([request.RequestId], ct);
        if (existing is not null)
            return existing.ServingId == servingId && existing.ParticipantId == request.ParticipantId &&
                existing.FoodTypeId == request.FoodTypeId && existing.ClosedAt is null
                ? NoContent()
                : Conflict(new { code = "offerClosed" });

        var order = await FindOrder(serving, request, ct);
        if (order is null || order.Quantity <= await FoodOrders.AllocatedQuantity(db, order, ct))
            return Conflict(new { code = "portionUnavailable" });

        db.FoodOffers.Add(new FoodOffer { Id = request.RequestId, ServingId = servingId, Order = order, OfferedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return NoContent();
    }

    [HttpPut("offers/{id:guid}/transfer")]
    [Authorize(Policy = "FoodMarketplace")]
    public async Task<IActionResult> TransferOffer(int servingId, Guid id, FoodTransferRequest request, CancellationToken ct)
    {
        await using var transaction = await FoodOrders.LockServing(db, servingId, ct);
        var offer = await db.FoodOffers.Include(o => o.Order.Participant).SingleOrDefaultAsync(o => o.ServingId == servingId && o.Id == id, ct);
        if (offer is null) return NotFound(new { code = "offerNotFound" });
        if (offer.ClosedAt is not null) return offer.BuyerId == request.BuyerId ? NoContent() : Conflict(new { code = "offerClosed" });
        if (offer.ParticipantId == request.BuyerId) return BadRequest(new { code = "sameParticipant" });
        if (offer.Order.Participant.IsAnnulled || offer.Order.Quantity <= 0) return Conflict(new { code = "portionUnavailable" });
        if (!await db.Participants.AnyAsync(p => p.Id == request.BuyerId && !p.IsAnnulled, ct))
            return NotFound(new { code = "participantNotFound" });

        var order = await db.ParticipantFoods.FindAsync([request.BuyerId, offer.FoodTypeId, offer.OrderDate], ct);
        if (order?.Quantity == int.MaxValue) return Conflict(new { code = "invalidOrder" });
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
        return NoContent();
    }

    [HttpDelete("offers/{id:guid}")]
    [Authorize(Policy = "FoodMarketplace")]
    public async Task<IActionResult> CancelOffer(int servingId, Guid id, CancellationToken ct)
    {
        await using var transaction = await FoodOrders.LockServing(db, servingId, ct);
        var offer = await db.FoodOffers.SingleOrDefaultAsync(o => o.ServingId == servingId && o.Id == id, ct);
        if (offer is null) return NotFound(new { code = "offerNotFound" });
        if (offer.BuyerId is not null) return Conflict(new { code = "offerClosed" });
        offer.ClosedAt ??= DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return NoContent();
    }

    private Task<ParticipantFood?> FindOrder(FoodServing serving, FoodPortionRequest request, CancellationToken ct) =>
        FoodOrders.ForServing(db, serving).SingleOrDefaultAsync(o => o.ParticipantId == request.ParticipantId && o.FoodTypeId == request.FoodTypeId, ct);
}
