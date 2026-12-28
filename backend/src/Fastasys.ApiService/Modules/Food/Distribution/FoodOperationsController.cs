using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Food.Distribution;

public record FoodParticipantDto(int Id, string Name, IReadOnlyList<FoodParticipantOrder> Orders);
public record FoodOfferDto(Guid Id, int ParticipantId, string ParticipantName, int FoodTypeId);

[ApiController]
[Route("api/food/servings/{servingId:int}")]
public class FoodOperationsController(FastasysDbContext db, IPortionOperations portions, IParticipantEligibility participants) : ControllerBase
{
    [HttpGet("participants/{lookup}")]
    [Authorize(Policy = "FoodParticipantLookup")]
    public async Task<ActionResult<FoodParticipantDto>> GetParticipant(int servingId, string lookup, CancellationToken ct)
    {
        var servingDate = await db.FoodServings.AsNoTracking().Where(s => s.Id == servingId).Select(s => (DateOnly?)s.Date).SingleOrDefaultAsync(ct);
        if (servingDate is null) return NotFound(new { code = "servingNotFound" });

        var number = ParticipantBadge.IdFromBarcode(lookup, servingDate.Value.Year) ??
            (int.TryParse(lookup, out var participantId) ? participantId : 0);
        if (number is <= 0 or > int.MaxValue) return NotFound(new { code = "participantNotFound" });
        var participant = await participants.ReadActiveIdentityAsync((int)number, ct);
        if (participant is null) return NotFound(new { code = "participantNotFound" });

        var orders = await portions.ReadParticipantOrdersAsync(servingId, participant.Id, ct);
        if (orders is null) return NotFound(new { code = "servingNotFound" });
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
