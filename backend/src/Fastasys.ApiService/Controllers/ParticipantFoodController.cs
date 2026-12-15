using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Controllers;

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

// An order the participant should have: a dish on a day and its portions
public record ParticipantFoodOrderFieldsDto(int? FoodTypeId, DateOnly? Date, int? Quantity);

// The page's "Opdater" (the previous system madtider[]): the orders the participant should have
public record UpdateParticipantFoodDto(IReadOnlyList<ParticipantFoodOrderFieldsDto>? Orders);

// The previous system ParticipantController::updateMadWear and ParticipantModel::handleFoodUpdate, for the food, on main's food
// orders (ParticipantFood). The previous system lets only Infonaut and admin change a participant's food ("Kun infonauter kan
// opdatere mad"); here it takes food_participant_edit, like main's food page's Deltagerbestillinger.
[ApiController]
[Route("api/participants/{participantId:int}/food")]
[Authorize(Policy = "FoodOrdering")]
public class ParticipantFoodController(FastasysDbContext db, ILogger<ParticipantFoodController> logger) : ControllerBase
{
    private const string NotFoundMessage = "Participant not found";

    // An existing order of the participant, as Validate and CheckAllocated see it
    public record CurrentOrder(int Quantity, int Allocated);

    [HttpGet]
    public async Task<ActionResult<ParticipantFoodDto>> Get(int participantId, CancellationToken ct)
    {
        if (!await db.Participants.AnyAsync(p => p.Id == participantId, ct))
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
    public async Task<IActionResult> Update(
        int participantId,
        [FromBody] UpdateParticipantFoodDto dto,
        CancellationToken ct
    )
    {
        if (!await db.Participants.AnyAsync(p => p.Id == participantId, ct))
            return NotFound(new { message = NotFoundMessage });

        var posted = dto.Orders ?? [];

        // Main's food endpoints lock the serving of an order while they change it, and so do handouts and marketplace
        // offers. Locking the servings of every order this touches keeps a handout from coming in between the check and
        // the save.
        var keys = await db
            .ParticipantFoods.AsNoTracking()
            .Where(o => o.ParticipantId == participantId)
            .Select(o => new { o.FoodTypeId, o.Date })
            .ToListAsync(ct);
        var dates = keys.Select(k => DateOnly.FromDateTime(k.Date))
            .Concat(posted.Where(o => o.Date != null).Select(o => o.Date!.Value))
            .Distinct()
            .ToArray();
        var typeIds = keys.Select(k => k.FoodTypeId)
            .Concat(posted.Where(o => o.FoodTypeId != null).Select(o => o.FoodTypeId!.Value))
            .Distinct()
            .ToArray();
        var servingIds = await db
            .FoodServings.Where(s => dates.Contains(s.Date) && s.FoodTypes.Any(t => typeIds.Contains(t.Id)))
            .Select(s => s.Id)
            .ToArrayAsync(ct);
        await using var transaction = await FoodOrders.LockServings(db, servingIds, ct);

        var current = await db.ParticipantFoods.Where(o => o.ParticipantId == participantId).ToListAsync(ct);
        var allocated = await db
            .ParticipantFoods.Where(o => o.ParticipantId == participantId)
            .Select(o => new
            {
                o.FoodTypeId,
                o.Date,
                Allocated = o.Handouts.Count(h => h.UndoneAt == null) + o.Offers.Count(f => f.ClosedAt == null),
            })
            .ToDictionaryAsync(o => (o.FoodTypeId, o.Date), o => o.Allocated, ct);
        var currentOrders = current.ToDictionary(
            o => (o.FoodTypeId, DateOnly.FromDateTime(o.Date)),
            o => new CurrentOrder(o.Quantity, allocated.GetValueOrDefault((o.FoodTypeId, o.Date)))
        );
        var choices = (
            await db
                .FoodServings.AsNoTracking()
                .SelectMany(s => s.FoodTypes.Where(t => t.IsActive), (s, t) => new { t.Id, s.Date })
                .ToListAsync(ct)
        )
            .Select(c => (c.Id, c.Date))
            .ToHashSet();

        var (isValid, error) = Validate(posted, currentOrders, choices);
        if (!isValid)
            return BadRequest(new { code = "invalidOrder", message = error });

        var (isAvailable, allocatedError) = CheckAllocated(posted, currentOrders);
        if (!isAvailable)
            return Conflict(new { code = "orderAlreadyAllocated", message = allocatedError });

        var wanted = posted.ToDictionary(o => (o.FoodTypeId!.Value, o.Date!.Value), o => o.Quantity!.Value);
        foreach (var order in current)
        {
            order.Quantity = wanted.GetValueOrDefault((order.FoodTypeId, DateOnly.FromDateTime(order.Date)));
        }

        foreach (var ((foodTypeId, date), quantity) in wanted.Where(w => !currentOrders.ContainsKey(w.Key)))
        {
            db.ParticipantFoods.Add(
                new ParticipantFood
                {
                    ParticipantId = participantId,
                    FoodTypeId = foodTypeId,
                    Date = FoodOrders.OrderDate(date),
                    Quantity = quantity,
                }
            );
        }

        try
        {
            await db.SaveChangesAsync(ct);
            if (transaction is not null)
                await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The food was changed at the same time, or a dish was removed meanwhile
            return Conflict(new { message = "The food orders were changed at the same time; try again" });
        }

        logger.LogInformation(
            "Food orders of participant {ParticipantId} updated by user {UserId}",
            participantId,
            CurrentUserId()
        );

        return NoContent();
    }

    // Returns whether the posted orders are valid and, if not, why. Invalid input is expected, so it never throws.
    // current holds the participant's orders by dish and day (with 0 portions too); choices are the dishes the page
    // offers on each day. An order the participant has (with portions) is kept without being a choice, like the
    // tickets and wear on this page; any other order must be one of the choices.
    public static (bool IsValid, string Error) Validate(
        IReadOnlyList<ParticipantFoodOrderFieldsDto> orders,
        IReadOnlyDictionary<(int FoodTypeId, DateOnly Date), CurrentOrder> current,
        IReadOnlySet<(int FoodTypeId, DateOnly Date)> choices
    )
    {
        var listed = new HashSet<(int, DateOnly)>();
        foreach (var order in orders)
        {
            if (order.FoodTypeId is not { } foodTypeId || order.Date is not { } date)
                return (false, "An order needs a dish and a day");
            // The previous system had one meal per row; main's orders have portions. 0 portions means no order: leave it out.
            if (order.Quantity is null or < 1)
                return (false, "The portions must be a whole number of 1 or more");
            if (!listed.Add((foodTypeId, date)))
                return (false, "A dish is listed twice on the same day");

            var isKept = current.TryGetValue((foodTypeId, date), out var had) && had.Quantity > 0;
            if (!isKept && !choices.Contains((foodTypeId, date)))
                return (false, "The dish isn't served on that day");
        }

        return (true, string.Empty);
    }

    // Returns whether every order keeps at least the portions that are handed out or offered on the marketplace (an
    // order left out gets 0 portions). Main's food page refuses the same (FoodController.SetOrder).
    public static (bool IsValid, string Error) CheckAllocated(
        IReadOnlyList<ParticipantFoodOrderFieldsDto> orders,
        IReadOnlyDictionary<(int FoodTypeId, DateOnly Date), CurrentOrder> current
    )
    {
        foreach (var ((foodTypeId, date), order) in current)
        {
            var quantity = orders.FirstOrDefault(o => o.FoodTypeId == foodTypeId && o.Date == date)?.Quantity ?? 0;
            if (quantity < order.Allocated)
                return (false, "Portions that are handed out or offered on the food marketplace can't be removed");
        }

        return (true, string.Empty);
    }

    // Breakfast, lunch, dinner; a dish without a meal last
    private static int MealOrder(MealPeriod? period) => period is { } meal ? (int)meal : int.MaxValue;

    private string? CurrentUserId() => User?.FindFirstValue(ClaimTypes.NameIdentifier);
}
