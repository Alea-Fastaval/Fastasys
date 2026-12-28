using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Wear.Catalog;
using Fastasys.ApiService.Modules.Wear.Persistence;
using Fastasys.ApiService.Modules.Wear.Contracts;
using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Wear.Orders;

// An order on the edit page: "{Amount} stk. {Name} str. {Size} — ( {CategoryName} - {UnitPrice} )"
public record ParticipantWearOrderRowDto(
    int Id,
    int WearTypeId,
    int WearPriceId,
    IReadOnlyList<int> AttributeIds,
    string Name,
    string? Size,
    string CategoryName,
    int UnitPrice,
    int Amount,
    bool IsReceived
);

// A wear type in the page's selects (the previous system wear/ajaxgetwear/:id:): its prices, "{CategoryName} - {Price}", in the
// order they were added, and its variants for the attribute selects
public record WearTypeOptionDto(
    int Id,
    string NameDanish,
    IReadOnlyList<WearPriceOptionDto> Prices,
    IReadOnlyList<IReadOnlyList<WearAttributeDto>> Variants
);

public record WearPriceOptionDto(int Id, string CategoryName, int Price);

// The Wear part of the previous system's "Rediger indgang, mad og wear" page (deltager/updatemadwear/:id:): the participant's
// orders and the wear types by position
public record ParticipantWearDto(
    int ParticipantId,
    IReadOnlyList<ParticipantWearOrderRowDto> Orders,
    IReadOnlyList<WearTypeOptionDto> WearTypes
);

// The previous system ParticipantController::updateMadWear and ParticipantModel::handleWearUpdate, for the wear. The previous system lets only
// Infonaut and admin change a participant's wear ("Kun infonauter kan opdatere wear"); here it takes
// wear_participant_edit.
[ApiController]
[Route("api/participants/{participantId:int}/wear")]
[Authorize(Policy = "ParticipantWearManagement")]
public class ParticipantWearController(FastasysDbContext db, ILogger<ParticipantWearController> logger, IReplaceWearOrders replacement, IParticipantEligibility eligibility) : ControllerBase
{
    private const string NotFoundMessage = "Participant not found";

    [HttpGet]
    public async Task<ActionResult<ParticipantWearDto>> Get(int participantId)
    {
        if (!await eligibility.ExistsAsync(participantId, default))
            return NotFound(new { message = NotFoundMessage });

        var orders = await WearOrderLoader.LoadAsync(
            db.ParticipantWearOrders.Where(o => o.ParticipantId == participantId)
        );
        var wearTypes = await db
            .WearTypes.AsNoTracking()
            .Include(w => w.Prices)
                .ThenInclude(p => p.ParticipantCategory)
            .Include(w => w.VariantAttributes)
                .ThenInclude(v => v.Attribute)
            .OrderBy(w => w.Position)
            .ThenBy(w => w.Id)
            .ToListAsync();

        return Ok(
            new ParticipantWearDto(
                participantId,
                orders
                    .Select(o => new ParticipantWearOrderRowDto(
                        o.Id,
                        o.WearTypeId,
                        o.WearPriceId,
                        o.Attributes.Select(a => a.Id).ToList(),
                        o.Name,
                        o.Size,
                        o.PriceCategoryName,
                        o.UnitPrice,
                        o.Amount,
                        o.IsReceived
                    ))
                    .ToList(),
                wearTypes
                    .Select(w => new WearTypeOptionDto(
                        w.Id,
                        w.NameDanish,
                        w.Prices.OrderBy(p => p.Id)
                            .Select(p => new WearPriceOptionDto(p.Id, p.ParticipantCategory.Name, p.Price))
                            .ToList(),
                        WearTypesController.Variants(w.VariantAttributes)
                    ))
                    .ToList()
            )
        );
    }

    // "Opdater": the list replaces the participant's orders. The previous system deleted all of them and added the posted ones
    // back, so "Udleveret" was reset on every order kept; a kept order now keeps it (fixed 2026-11-26). The previous system saved
    // any amount and any attributes it was sent; an amount must now be 1 or more and the attributes must be a choice in
    // one of the wear type's variants (fixed 2026-11-26).
    [HttpPut]
    public async Task<IActionResult> Update(int participantId, [FromBody] UpdateParticipantWearDto dto)
    {
        if (!await eligibility.ExistsAsync(participantId, default))
            return NotFound(new { message = NotFoundMessage });

        var result = await replacement.ExecuteAsync(participantId, dto);
        if (result.Outcome == ReplaceWearOutcome.Invalid)
            return BadRequest(new { message = result.Error });
        if (result.Outcome == ReplaceWearOutcome.Conflict)
            return Conflict(new { message = result.Error });

        logger.LogInformation(
            "Wear orders of participant {ParticipantId} updated by user {UserId}",
            participantId,
            CurrentUserId()
        );

        return NoContent();
    }

    private string? CurrentUserId() => User?.FindFirstValue(ClaimTypes.NameIdentifier);
}
