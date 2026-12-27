using Fastasys.ApiService.Conventions;
using System.ComponentModel.DataAnnotations;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Food.Domain;
using Fastasys.ApiService.Modules.Food.Orders;
using Fastasys.ApiService.Modules.Food.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Modules.Food.Catalog;

public record FoodTypeRequest([Required, MaxLength(256)] string Name, [Required, MaxLength(256)] string NameEnglish,
    [Required] decimal? Price, [Required] MealPeriod? MealPeriod, [Required] FoodDiet? Diet, [Required] int[] ServingIds);

public record FoodServingRequest([Required] DateOnly? Date, [Required] MealPeriod? MealPeriod,
    [Required] TimeOnly? StartsAt, [Required] TimeOnly? EndsAt);

public record FoodServingDto(int Id, DateOnly Date, MealPeriod MealPeriod, TimeOnly StartsAt, TimeOnly EndsAt, int[] FoodTypeIds, bool IsCurrent);

public record FoodServingCount(int FoodTypeId, int Ordered, int HandedOut);
public record DatedFoodCount(DateTime Date, int FoodTypeId, int Ordered, int HandedOut);
public record ServingTimesRequest([Required] TimeOnly? StartsAt, [Required] TimeOnly? EndsAt);

public record OrderFoodDto(int ParticipantId, int FoodTypeId, DateTime Date, int Quantity = 1);

public record SetFoodOrderDto(int ParticipantId, int FoodTypeId, [Required, Range(0, int.MaxValue)] int? Quantity);

[ApiController]
[Authorize]
[Route("api/food")]
public class FoodController(FastasysDbContext db, ServingOrderOperations orders) : ControllerBase
{
    [AllowAnonymous]
    [HttpGet("types")]
    public Task<List<FoodType>> GetTypes(CancellationToken ct) =>
        db.FoodTypes.AsNoTracking().Where(food => food.IsActive).OrderBy(food => food.Name).ToListAsync(ct);

    [HttpPost("types")]
    [Authorize(Policy = "FoodManagement")]
    public async Task<ActionResult<FoodType>> CreateType(FoodTypeRequest request, CancellationToken ct)
    {
        var food = new FoodType();
        if (!ApplyType(food, request)) return BadRequest(new { code = "invalidType" });
        if (request.ServingIds.Length != 1) return BadRequest(new { code = "invalidTypeServings" });
        await using var transaction = await FoodOrders.LockServings(db, request.ServingIds, ct);
        var servings = await LoadTypeServings(null, request.ServingIds, ct);
        if (!ValidTypeServings(servings, request)) return BadRequest(new { code = "invalidTypeServings" });
        db.FoodTypes.Add(food);
        foreach (var serving in servings) serving.FoodTypes.Add(food);
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return StatusCode(StatusCodes.Status201Created, food);
    }

    [HttpPut("types/{id:int}")]
    [Authorize(Policy = "FoodManagement")]
    public async Task<ActionResult<FoodType>> UpdateType(int id, FoodTypeRequest request, CancellationToken ct)
    {
        if (request.ServingIds.Length != 1) return BadRequest(new { code = "invalidTypeServings" });
        await using var transaction = await FoodOrders.LockTypes(db, [id], ct);
        var food = await db.FoodTypes.FindAsync([id], ct);
        if (food is null || !food.IsActive) return NotFound(new { code = "typeNotFound" });
        if (!ApplyType(food, request)) return BadRequest(new { code = "invalidType" });
        if (transaction is not null)
        {
            var previousIds = await db.FoodServings.Where(s => s.FoodTypes.Any(t => t.Id == id)).Select(s => s.Id).ToArrayAsync(ct);
            await FoodOrders.LockServingRows(db, previousIds.Union(request.ServingIds).ToArray(), ct);
        }
        var servings = await LoadTypeServings(id, request.ServingIds, ct);
        if (!ValidTypeServings(servings, request)) return BadRequest(new { code = "invalidTypeServings" });
        var removed = servings.Where(s => !request.ServingIds.Contains(s.Id)).ToArray();
        if (removed.Length > 0)
        {
            var dates = removed.Select(s => FoodDates.OrderDate(s.Date)).ToArray();
            if (await db.ParticipantFoods.AnyAsync(o => o.FoodTypeId == id && dates.Contains(o.Date) &&
                (o.Quantity > 0 || o.Handouts.Any() || o.Offers.Any()), ct))
                return Conflict(new { code = "servingHasOrders" });
        }

        foreach (var serving in removed) serving.FoodTypes.Remove(food);
        foreach (var serving in servings.Where(s => request.ServingIds.Contains(s.Id) && !s.FoodTypes.Contains(food)))
            serving.FoodTypes.Add(food);

        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return food;
    }

    [HttpDelete("types/{id:int}")]
    [Authorize(Policy = "FoodManagement")]
    public async Task<IActionResult> DeleteType(int id, CancellationToken ct)
    {
        await using var transaction = await FoodOrders.LockTypes(db, [id], ct);
        var food = await db.FoodTypes.FindAsync([id], ct);
        if (food is null) return NotFound(new { code = "typeNotFound" });
        if (!food.IsActive) return NoContent();

        if (transaction is not null)
        {
            var servingIds = await db.FoodServings.Where(s => s.FoodTypes.Any(t => t.Id == id)).Select(s => s.Id).ToArrayAsync(ct);
            await FoodOrders.LockServingRows(db, servingIds, ct);
        }

        if (await db.ParticipantFoods.AnyAsync(o => o.FoodTypeId == id &&
            (o.Quantity > 0 || o.Handouts.Any() || o.Offers.Any()), ct))
            return Conflict(new { code = "typeHasOrders" });

        var servings = await LoadTypeServings(id, [], ct);
        foreach (var serving in servings) serving.FoodTypes.Remove(food);
        food.IsActive = false;
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return NoContent();
    }

    [HttpGet("servings")]
    [Authorize(Policy = "FoodServingView")]
    public async Task<IReadOnlyList<FoodServingDto>> GetServings(CancellationToken ct)
    {
        var now = ConventionTime.LocalFromUtc(DateTime.UtcNow);
        var servings = await db.FoodServings.AsNoTracking().Include(s => s.FoodTypes)
            .OrderBy(s => s.Date).ThenBy(s => s.StartsAt).ToListAsync(ct);
        return servings.Select(s => MapServing(s, now)).ToArray();
    }

    [HttpPost("servings")]
    [Authorize(Policy = "FoodManagement")]
    public async Task<ActionResult<FoodServingDto>> CreateServing(FoodServingRequest request, CancellationToken ct)
    {
        if (request.Date is not DateOnly date || request.MealPeriod is not MealPeriod period || !Enum.IsDefined(period) ||
            request.StartsAt is not TimeOnly starts || request.EndsAt is not TimeOnly ends || !FoodCatalogRules.ValidWindow(starts, ends))
            return BadRequest(new { code = "invalidServing" });

        if (await db.FoodServings.AnyAsync(s => s.Date == date && s.MealPeriod == period, ct))
            return Conflict(new { code = "servingExists" });

        var serving = new FoodServing { Date = date, MealPeriod = period, StartsAt = starts, EndsAt = ends };
        db.FoodServings.Add(serving);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Conflict(new { code = "servingExists" });
        }
        return StatusCode(StatusCodes.Status201Created, MapServing(serving, ConventionTime.LocalFromUtc(DateTime.UtcNow)));
    }

    [HttpPut("servings/{id:int}")]
    [Authorize(Policy = "FoodManagement")]
    public async Task<ActionResult<FoodServingDto>> UpdateServing(int id, ServingTimesRequest request, CancellationToken ct)
    {
        if (request.StartsAt is not TimeOnly starts || request.EndsAt is not TimeOnly ends || !FoodCatalogRules.ValidWindow(starts, ends))
            return BadRequest(new { code = "invalidServing" });

        await using var transaction = await FoodOrders.LockServing(db, id, ct);
        var serving = await db.FoodServings.Include(s => s.FoodTypes).SingleOrDefaultAsync(s => s.Id == id, ct);
        if (serving is null) return NotFound(new { code = "servingNotFound" });
        serving.StartsAt = starts;
        serving.EndsAt = ends;
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return MapServing(serving, ConventionTime.LocalFromUtc(DateTime.UtcNow));
    }

    [HttpDelete("servings/{id:int}")]
    [Authorize(Policy = "FoodManagement")]
    public async Task<IActionResult> DeleteServing(int id, CancellationToken ct)
    {
        await using var transaction = await FoodOrders.LockServing(db, id, ct);
        var serving = await db.FoodServings.Include(s => s.FoodTypes).SingleOrDefaultAsync(s => s.Id == id, ct);
        if (serving is null) return NotFound(new { code = "servingNotFound" });
        if (serving.FoodTypes.Count > 0) return Conflict(new { code = "servingHasDishes" });
        db.FoodServings.Remove(serving);
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return NoContent();
    }

    [HttpGet("servings/counts")]
    [Authorize(Policy = "FoodServingView")]
    public Task<List<DatedFoodCount>> GetAllCounts(CancellationToken ct) =>
        db.ParticipantFoods.Where(o => !o.Participant.IsAnnulled && o.Quantity > 0 &&
                db.FoodServings.Any(s => s.Date == DateOnly.FromDateTime(o.Date) && s.FoodTypes.Any(t => t.Id == o.FoodTypeId)))
            .GroupBy(o => new { o.Date, o.FoodTypeId })
            .Select(g => new DatedFoodCount(g.Key.Date, g.Key.FoodTypeId, g.Sum(o => o.Quantity),
                g.Sum(o => o.Handouts.Count(h => h.UndoneAt == null))))
            .ToListAsync(ct);

    [HttpGet("servings/{id:int}/counts")]
    [Authorize(Policy = "FoodServingView")]
    public async Task<ActionResult<IReadOnlyList<FoodServingCount>>> GetCounts(int id, CancellationToken ct)
    {
        var serving = await FoodOrders.GetServing(db, id, ct);
        if (serving is null) return NotFound(new { code = "servingNotFound" });
        var counts = await FoodOrders.ForServing(db, serving).AsNoTracking()
            .Select(order => new FoodServingCount(order.FoodTypeId, order.Quantity, order.Handouts.Count(h => h.UndoneAt == null)))
            .ToListAsync(ct);
        var byType = counts.ToLookup(row => row.FoodTypeId);
        return Ok(serving.FoodTypes.Select(type => new FoodServingCount(type.Id, byType[type.Id].Sum(row => row.Ordered), byType[type.Id].Sum(row => row.HandedOut))));
    }

    [HttpPut("servings/{id:int}/order")]
    [Authorize(Policy = "FoodOrdering")]
    public async Task<IActionResult> SetOrder(int id, SetFoodOrderDto request, CancellationToken ct) =>
        OrderResult(await orders.SetOrder(id, request, ct));

    [HttpPost("order")]
    [Authorize(Policy = "FoodOrdering")]
    public async Task<IActionResult> OrderFood(OrderFoodDto request, CancellationToken ct) =>
        OrderResult(await orders.OrderFood(request, ct));

    private IActionResult OrderResult(ServingOrderResult result) => result.Outcome switch
    {
        ServingOrderOutcome.Created => Ok(new { message = "Food ordered successfully" }),
        ServingOrderOutcome.NoContent => NoContent(),
        ServingOrderOutcome.Invalid => BadRequest(new { code = result.Code }),
        ServingOrderOutcome.Missing => NotFound(new { code = result.Code }),
        _ => Conflict(new { code = result.Code }),
    };

    private Task<List<FoodServing>> LoadTypeServings(int? typeId, int[] servingIds, CancellationToken ct) =>
        db.FoodServings.Include(s => s.FoodTypes)
            .Where(s => servingIds.Contains(s.Id) || s.FoodTypes.Any(type => type.Id == typeId)).ToListAsync(ct);

    private static bool ValidTypeServings(List<FoodServing> servings, FoodTypeRequest request)
    {
        return servings.Any(s => s.Id == request.ServingIds[0] && s.MealPeriod == request.MealPeriod);
    }

    private static bool ApplyType(FoodType food, FoodTypeRequest request)
    {
        var values = FoodCatalogRules.Normalize(request.Name, request.NameEnglish, request.Price, request.MealPeriod, request.Diet);
        if (values is null) return false;
        food.Name = values.Name;
        food.NameEnglish = values.NameEnglish;
        food.Price = values.Price;
        food.MealPeriod = values.MealPeriod;
        food.Diet = values.Diet;
        return true;
    }

    private static FoodServingDto MapServing(FoodServing serving, DateTime now) => new(
        serving.Id, serving.Date, serving.MealPeriod, serving.StartsAt, serving.EndsAt,
        serving.FoodTypes.Select(type => type.Id).Order().ToArray(),
        DateOnly.FromDateTime(now) == serving.Date && TimeOnly.FromDateTime(now) >= serving.StartsAt && TimeOnly.FromDateTime(now) < serving.EndsAt
    );
}
