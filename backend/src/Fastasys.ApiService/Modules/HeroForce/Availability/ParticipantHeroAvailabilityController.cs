using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Fastasys.ApiService.Modules.Participants.Contracts;
using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Modules.HeroForce.Availability;

// The previous system ParticipantController::updateGDSTilmeldinger and ParticipantModel::updateGDSTilmeldinger. The previous system let any
// role with ParticipantController/* change it (hiding the link from its Read-only roles); here it takes
// hero_force_participant_edit. The previous system offered only the periods of the chosen category's shifts; the hero force isn't
// ported, so any convention day and part of a day can be chosen, like in the signup (agreed 2026-11-26).
[ApiController]
[Route("api/participants/{participantId:int}/hero-availability")]
[Authorize(Policy = "ParticipantHeroForceManagement")]
public class ParticipantHeroAvailabilityController(
    FastasysDbContext db,
    IOptions<ConventionOptions> convention,
    ILogger<ParticipantHeroAvailabilityController> logger,
    IParticipantEligibility participants,
    IHeroAvailabilityFacts facts,
    IHeroAvailabilityEditor editor
) : ControllerBase
{
    private const string NotFoundMessage = "Participant not found";

    [HttpGet]
    public async Task<ActionResult<ParticipantHeroAvailabilityDto>> Get(int participantId, CancellationToken ct = default)
    {
        if (!await participants.ExistsAsync(participantId, ct))
            return NotFound(new { message = NotFoundMessage });

        var categories = await editor.ReadCategoriesAsync(ct);

        return Ok(new ParticipantHeroAvailabilityDto(participantId, await facts.ReadAsync(participantId, ct), categories));
    }

    // "Opdater": the list replaces the participant's periods. The previous system deleted them all and added the posted ones back,
    // skipping a period without a category (PHP's empty() on "0"), so saving dropped every period the signup had saved
    // for any category, and the same period twice failed on its primary key after the delete; now a period listed
    // twice is kept once and nothing changes unless all of it is saved (fixed 2026-11-26).
    [HttpPut]
    public async Task<IActionResult> Update(int participantId, [FromBody] UpdateParticipantHeroAvailabilityDto dto, CancellationToken ct = default)
    {
        if (!await participants.ExistsAsync(participantId, ct))
            return NotFound(new { message = NotFoundMessage });

        var dates = await ConventionOptions.ReadEffectiveAsync(db, convention.Value, HttpContext?.RequestAborted ?? default);
        var result = await editor.ReplaceAsync(participantId, dto.Availability ?? [], dates.Start, dates.End, ct);
        if (result.Status == HeroAvailabilityWriteStatus.Invalid) return BadRequest(new { message = result.Error });
        if (result.Status == HeroAvailabilityWriteStatus.Conflict) return Conflict(new { message = result.Error });

        logger.LogInformation(
            "Hero force availability of participant {ParticipantId} updated by user {UserId}",
            participantId,
            CurrentUserId()
        );

        return NoContent();
    }

    private string? CurrentUserId() => User?.FindFirstValue(ClaimTypes.NameIdentifier);
}
