using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Food.Persistence;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Food.Distribution;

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
public class FoodOperationsController(FastasysDbContext db, PortionOperations portions, IParticipantEligibility participants) : ControllerBase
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
        var participant = await participants.ReadActiveIdentityAsync((int)number, ct);
        if (participant is null) return NotFound(new { code = "participantNotFound" });

        var orders = await FoodOrders.ForServing(db, serving)
            .Where(item => item.ParticipantId == number && item.Quantity > 0)
            .OrderBy(item => item.FoodTypeId)
            .Select(item => new FoodParticipantOrder(item.FoodTypeId, item.Quantity,
                item.Handouts.Count(h => h.UndoneAt == null), item.Offers.Count(o => o.ClosedAt == null)))
            .ToListAsync(ct);
        return new FoodParticipantDto(participant.Id, participant.Name, orders);
    }

    [HttpPost("handouts")]
    [Authorize(Policy = "FoodDistribution")]
    public async Task<IActionResult> HandOut(int servingId, FoodPortionRequest request, CancellationToken ct) =>
        ToHttp(await portions.HandOut(servingId, request, ct));

    [HttpPut("handouts/{id:guid}/undo")]
    [Authorize(Policy = "FoodDistribution")]
    public async Task<IActionResult> UndoHandout(int servingId, Guid id, CancellationToken ct) =>
        ToHttp(await portions.UndoHandout(servingId, id, ct));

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
    public async Task<IActionResult> CreateOffer(int servingId, FoodPortionRequest request, CancellationToken ct) =>
        ToHttp(await portions.CreateOffer(servingId, request, ct));

    [HttpPut("offers/{id:guid}/transfer")]
    [Authorize(Policy = "FoodMarketplace")]
    public async Task<IActionResult> TransferOffer(int servingId, Guid id, FoodTransferRequest request, CancellationToken ct) =>
        ToHttp(await portions.TransferOffer(servingId, id, request, ct));

    [HttpDelete("offers/{id:guid}")]
    [Authorize(Policy = "FoodMarketplace")]
    public async Task<IActionResult> CancelOffer(int servingId, Guid id, CancellationToken ct) =>
        ToHttp(await portions.CancelOffer(servingId, id, ct));

    private IActionResult ToHttp(PortionResult result) => result.Outcome switch
    {
        PortionOutcome.Ok => Ok(new { id = result.Id }),
        PortionOutcome.NoContent => NoContent(),
        PortionOutcome.Invalid => BadRequest(new { code = result.Code }),
        PortionOutcome.Missing => NotFound(new { code = result.Code }),
        _ => Conflict(new { code = result.Code }),
    };
}
