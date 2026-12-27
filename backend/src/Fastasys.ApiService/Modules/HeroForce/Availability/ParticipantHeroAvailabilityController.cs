using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Fastasys.ApiService.Modules.HeroForce.Domain;
using Fastasys.ApiService.Modules.Participants.Contracts;
using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Modules.HeroForce.Availability;

// A category in the edit page's select (the previous system gdscategories.name_da)
public record HeroTaskCategoryDto(int Id, string NameDanish);

// The previous system deltager/updategdstilmeldinger/:id: ("Opdater Heltestyrke Tilmeldinger"): the participant's periods by day
// and time, and the categories in id order
public record ParticipantHeroAvailabilityDto(
    int ParticipantId,
    IReadOnlyList<HeroAvailabilityDto> Availability,
    IReadOnlyList<HeroTaskCategoryDto> Categories
);

// The page's "Opdater": the periods the participant should have
public record UpdateParticipantHeroAvailabilityDto(IReadOnlyList<HeroAvailabilityFieldsDto>? Availability);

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
    IHeroAvailabilityFacts facts
) : ControllerBase
{
    private const string NotFoundMessage = "Participant not found";

    [HttpGet]
    public async Task<ActionResult<ParticipantHeroAvailabilityDto>> Get(int participantId, CancellationToken ct = default)
    {
        if (!await participants.ExistsAsync(participantId, ct))
            return NotFound(new { message = NotFoundMessage });

        var categories = await db
            .HeroTaskCategories.AsNoTracking()
            .OrderBy(c => c.Id)
            .Select(c => new HeroTaskCategoryDto(c.Id, c.NameDanish))
            .ToListAsync();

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

        var current = await db.ParticipantHeroAvailability.Where(a => a.ParticipantId == participantId).ToListAsync();
        var categoryIds = (await db.HeroTaskCategories.Select(c => c.Id).ToListAsync()).ToHashSet();
        var posted = dto.Availability ?? [];
        var dates = await ConventionOptions.ReadEffectiveAsync(db, convention.Value, HttpContext?.RequestAborted ?? default);
        var (isValid, error) = HeroAvailabilityRules.Validate(posted, categoryIds, dates.Start, dates.End, current.Select(a => a.Date).ToHashSet());
        if (!isValid)
            return BadRequest(new { message = error });

        var wanted = posted.Select(a => (a.Date!.Value, a.Period!.Value, a.CategoryId)).ToHashSet();
        db.ParticipantHeroAvailability.RemoveRange(
            current.Where(a => !wanted.Contains((a.Date, a.Period, a.CategoryId)))
        );
        foreach (var (date, period, categoryId) in wanted)
        {
            if (!current.Any(a => a.Date == date && a.Period == period && a.CategoryId == categoryId))
            {
                db.ParticipantHeroAvailability.Add(
                    new ParticipantHeroAvailability
                    {
                        ParticipantId = participantId,
                        Date = date,
                        Period = period,
                        CategoryId = categoryId,
                    }
                );
            }
        }

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // The periods were changed at the same time
            return Conflict(new { message = "The hero force periods were changed at the same time; try again" });
        }

        logger.LogInformation(
            "Hero force availability of participant {ParticipantId} updated by user {UserId}",
            participantId,
            CurrentUserId()
        );

        return NoContent();
    }

    private string? CurrentUserId() => User?.FindFirstValue(ClaimTypes.NameIdentifier);
}
