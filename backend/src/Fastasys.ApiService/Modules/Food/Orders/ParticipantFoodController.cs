using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Food.Orders;

// A dish on a day in the Mad part's select (main's food model: a dish is served at one meal on one day). The page
// shows it as "{short day} · {meal} · {name} ({diet})".
public record ParticipantFoodChoiceDto(
    int FoodTypeId,
    DateOnly Date,
    string NameDanish,
    string NameEnglish,
    MealPeriod? MealPeriod,
    FoodDiet? Diet
);

// One of the participant's food orders: the dish and day, the portions ordered, and how many of those portions are
// handed out or offered on the food marketplace (Allocated). The page can't set the portions below Allocated.
public record ParticipantFoodOrderDto(
    int FoodTypeId,
    DateOnly Date,
    string NameDanish,
    string NameEnglish,
    MealPeriod? MealPeriod,
    FoodDiet? Diet,
    int Quantity,
    int Allocated
);

// The Mad part of the previous system's "Rediger indgang, mad og wear" page (deltager/updatemadwear/:id:): the participant's orders
// (by day, meal and name) and every dish the select offers (by day, serving time and name)
public record ParticipantFoodDto(
    int ParticipantId,
    IReadOnlyList<ParticipantFoodOrderDto> Orders,
    IReadOnlyList<ParticipantFoodChoiceDto> Choices
);

// The page's "Opdater" (the previous system madtider[]): the orders the participant should have
public record UpdateParticipantFoodDto(IReadOnlyList<ParticipantFoodOrderFieldsDto>? Orders);

// The previous system ParticipantController::updateMadWear and ParticipantModel::handleFoodUpdate, for the food, on main's food
// orders (ParticipantFood). The previous system lets only Infonaut and admin change a participant's food ("Kun infonauter kan
// opdatere mad"); here it takes food_participant_edit, like main's food page's Deltagerbestillinger.
[ApiController]
[Route("api/participants/{participantId:int}/food")]
[Authorize(Policy = "FoodOrdering")]
public class ParticipantFoodController(FastasysDbContext db, IReplaceParticipantOrders replace, IParticipantEligibility participants, ILogger<ParticipantFoodController> logger) : ControllerBase
{
    private const string NotFoundMessage = "Participant not found";

    [HttpGet]
    public async Task<ActionResult<ParticipantFoodDto>> Get(int participantId, CancellationToken ct)
    {
        if (!await participants.ExistsAsync(participantId, ct))
            return NotFound(new { message = NotFoundMessage });

        // Ordered by name in the database; the stable sort below keeps that order within a day and meal
        var orders = await db
            .ParticipantFoods.AsNoTracking()
            .Where(o => o.ParticipantId == participantId && o.Quantity > 0)
            .OrderBy(o => o.FoodType.Name)
            .Select(o => new
            {
                o.FoodTypeId,
                o.Date,
                o.FoodType.Name,
                o.FoodType.NameEnglish,
                o.FoodType.MealPeriod,
                o.FoodType.Diet,
                o.Quantity,
                Allocated = o.Handouts.Count(h => h.UndoneAt == null) + o.Offers.Count(f => f.ClosedAt == null),
            })
            .ToListAsync(ct);

        var choices = await db
            .FoodServings.AsNoTracking()
            .SelectMany(
                s => s.FoodTypes.Where(t => t.IsActive),
                (s, t) => new
                {
                    s.Date,
                    s.StartsAt,
                    s.MealPeriod,
                    t.Id,
                    t.Name,
                    t.NameEnglish,
                    t.Diet,
                }
            )
            .OrderBy(c => c.Date)
            .ThenBy(c => c.StartsAt)
            .ThenBy(c => c.Name)
            .ToListAsync(ct);

        return Ok(
            new ParticipantFoodDto(
                participantId,
                orders
                    .OrderBy(o => o.Date)
                    .ThenBy(o => MealOrder(o.MealPeriod))
                    .Select(o => new ParticipantFoodOrderDto(
                        o.FoodTypeId,
                        DateOnly.FromDateTime(o.Date),
                        o.Name,
                        o.NameEnglish,
                        o.MealPeriod,
                        o.Diet,
                        o.Quantity,
                        o.Allocated
                    ))
                    .ToList(),
                choices
                    .DistinctBy(c => (c.Id, c.Date))
                    .Select(c => new ParticipantFoodChoiceDto(
                        c.Id,
                        c.Date,
                        c.Name,
                        c.NameEnglish,
                        c.MealPeriod,
                        c.Diet
                    ))
                    .ToList()
            )
        );
    }

    // "Opdater": the list replaces the participant's orders. The previous system deleted every meal and added the posted ones back,
    // so "Udleveret" was reset on every meal kept. Here a kept order keeps its handouts, and an order that is left out
    // gets 0 portions (main's food page does the same), so its handout history stays. Portions that are handed out or
    // offered on the food marketplace can't be taken away (main's rule, 409 orderAlreadyAllocated).
    [HttpPut]
    public async Task<IActionResult> Update(int participantId, [FromBody] UpdateParticipantFoodDto dto, CancellationToken ct)
    {
        var result = await replace.ExecuteAsync(participantId, dto.Orders, ct);
        switch (result.Outcome)
        {
            case ParticipantOrderOutcome.Missing: return NotFound(new { message = result.Message });
            case ParticipantOrderOutcome.Invalid: return BadRequest(new { code = "invalidOrder", message = result.Message });
            case ParticipantOrderOutcome.Allocated: return Conflict(new { code = "orderAlreadyAllocated", message = result.Message });
            case ParticipantOrderOutcome.Conflict: return Conflict(new { message = result.Message });
        }
        logger.LogInformation("Food orders of participant {ParticipantId} updated by user {UserId}", participantId, CurrentUserId());
        return NoContent();
    }

    // Breakfast, lunch, dinner; a dish without a meal last
    private static int MealOrder(MealPeriod? period) => period is { } meal ? (int)meal : int.MaxValue;

    private string? CurrentUserId() => User?.FindFirstValue(ClaimTypes.NameIdentifier);
}
