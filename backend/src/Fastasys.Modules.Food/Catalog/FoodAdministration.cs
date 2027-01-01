using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Food.Domain;
using Fastasys.ApiService.Modules.Food.Persistence;
using Fastasys.Modules.Food.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Modules.Food.Catalog;

internal sealed class FoodAdministration(FoodDbContext db) : IFoodAdministration
{
    public async Task<List<FoodTypeView>> GetTypes(CancellationToken ct) =>
        (await db.FoodTypes.AsNoTracking().Where(food => food.IsActive).OrderBy(food => food.Name).ToListAsync(ct)).Select(MapType).ToList();

    public async Task<FoodCatalogResult<FoodTypeView>> CreateType(FoodTypeRequest request, CancellationToken ct)
    {
        var food = new FoodType();
        if (!ApplyType(food, request)) return new(FoodCatalogStatus.Invalid, Code: "invalidType");
        if (request.ServingIds.Length != 1) return new(FoodCatalogStatus.Invalid, Code: "invalidTypeServings");
        await using var transaction = await FoodOrders.LockServings(db, request.ServingIds, ct);
        var servings = await LoadTypeServings(null, request.ServingIds, ct);
        if (!ValidTypeServings(servings, request)) return new(FoodCatalogStatus.Invalid, Code: "invalidTypeServings");
        db.FoodTypes.Add(food);
        foreach (var serving in servings) serving.FoodTypes.Add(food);
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return new(FoodCatalogStatus.Created, MapType(food));
    }

    public async Task<FoodCatalogResult<FoodTypeView>> UpdateType(int id, FoodTypeRequest request, CancellationToken ct)
    {
        if (request.ServingIds.Length != 1) return new(FoodCatalogStatus.Invalid, Code: "invalidTypeServings");
        await using var transaction = await FoodOrders.LockTypes(db, [id], ct);
        var food = await db.FoodTypes.FindAsync([id], ct);
        if (food is null || !food.IsActive) return new(FoodCatalogStatus.Missing, Code: "typeNotFound");
        if (!ApplyType(food, request)) return new(FoodCatalogStatus.Invalid, Code: "invalidType");
        if (transaction is not null)
        {
            var previousIds = await db.FoodServings.Where(s => s.FoodTypes.Any(t => t.Id == id)).Select(s => s.Id).ToArrayAsync(ct);
            await FoodOrders.LockServingRows(db, previousIds.Union(request.ServingIds).ToArray(), ct);
        }
        var servings = await LoadTypeServings(id, request.ServingIds, ct);
        if (!ValidTypeServings(servings, request)) return new(FoodCatalogStatus.Invalid, Code: "invalidTypeServings");
        var removed = servings.Where(s => !request.ServingIds.Contains(s.Id)).ToArray();
        if (removed.Length > 0)
        {
            var dates = removed.Select(s => FoodDates.OrderDate(s.Date)).ToArray();
            if (await db.ParticipantFoods.AnyAsync(o => o.FoodTypeId == id && dates.Contains(o.Date) &&
                (o.Quantity > 0 || o.Handouts.Any() || o.Offers.Any()), ct))
                return new(FoodCatalogStatus.Conflict, Code: "servingHasOrders");
        }

        foreach (var serving in removed) serving.FoodTypes.Remove(food);
        foreach (var serving in servings.Where(s => request.ServingIds.Contains(s.Id) && !s.FoodTypes.Contains(food)))
            serving.FoodTypes.Add(food);

        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return new(FoodCatalogStatus.Ok, MapType(food));
    }

    public async Task<FoodCatalogResult<object>> DeleteType(int id, CancellationToken ct)
    {
        await using var transaction = await FoodOrders.LockTypes(db, [id], ct);
        var food = await db.FoodTypes.FindAsync([id], ct);
        if (food is null) return new(FoodCatalogStatus.Missing, Code: "typeNotFound");
        if (!food.IsActive) return new(FoodCatalogStatus.NoContent);

        if (transaction is not null)
        {
            var servingIds = await db.FoodServings.Where(s => s.FoodTypes.Any(t => t.Id == id)).Select(s => s.Id).ToArrayAsync(ct);
            await FoodOrders.LockServingRows(db, servingIds, ct);
        }

        if (await db.ParticipantFoods.AnyAsync(o => o.FoodTypeId == id &&
            (o.Quantity > 0 || o.Handouts.Any() || o.Offers.Any()), ct))
            return new(FoodCatalogStatus.Conflict, Code: "typeHasOrders");

        var servings = await LoadTypeServings(id, [], ct);
        foreach (var serving in servings) serving.FoodTypes.Remove(food);
        food.IsActive = false;
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return new(FoodCatalogStatus.NoContent);
    }

    public async Task<IReadOnlyList<FoodServingDto>> GetServings(DateTime now, CancellationToken ct)
    {
        var servings = await db.FoodServings.AsNoTracking().Include(s => s.FoodTypes)
            .OrderBy(s => s.Date).ThenBy(s => s.StartsAt).ToListAsync(ct);
        return servings.Select(s => MapServing(s, now)).ToArray();
    }

    public async Task<FoodCatalogResult<FoodServingDto>> CreateServing(FoodServingRequest request, DateTime now, CancellationToken ct)
    {
        if (request.Date is not DateOnly date || request.MealPeriod is not MealPeriod period || !Enum.IsDefined(period) ||
            request.StartsAt is not TimeOnly starts || request.EndsAt is not TimeOnly ends || !FoodCatalogRules.ValidWindow(starts, ends))
            return new(FoodCatalogStatus.Invalid, Code: "invalidServing");

        if (await db.FoodServings.AnyAsync(s => s.Date == date && s.MealPeriod == period, ct))
            return new(FoodCatalogStatus.Conflict, Code: "servingExists");

        var serving = new FoodServing { Date = date, MealPeriod = period, StartsAt = starts, EndsAt = ends };
        db.FoodServings.Add(serving);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return new(FoodCatalogStatus.Conflict, Code: "servingExists");
        }
        return new(FoodCatalogStatus.Created, MapServing(serving, now));
    }

    public async Task<FoodCatalogResult<FoodServingDto>> UpdateServing(int id, ServingTimesRequest request, DateTime now, CancellationToken ct)
    {
        if (request.StartsAt is not TimeOnly starts || request.EndsAt is not TimeOnly ends || !FoodCatalogRules.ValidWindow(starts, ends))
            return new(FoodCatalogStatus.Invalid, Code: "invalidServing");

        await using var transaction = await FoodOrders.LockServing(db, id, ct);
        var serving = await db.FoodServings.Include(s => s.FoodTypes).SingleOrDefaultAsync(s => s.Id == id, ct);
        if (serving is null) return new(FoodCatalogStatus.Missing, Code: "servingNotFound");
        serving.StartsAt = starts;
        serving.EndsAt = ends;
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return new(FoodCatalogStatus.Ok, MapServing(serving, now));
    }

    public async Task<FoodCatalogResult<object>> DeleteServing(int id, CancellationToken ct)
    {
        await using var transaction = await FoodOrders.LockServing(db, id, ct);
        var serving = await db.FoodServings.Include(s => s.FoodTypes).SingleOrDefaultAsync(s => s.Id == id, ct);
        if (serving is null) return new(FoodCatalogStatus.Missing, Code: "servingNotFound");
        if (serving.FoodTypes.Count > 0) return new(FoodCatalogStatus.Conflict, Code: "servingHasDishes");
        db.FoodServings.Remove(serving);
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return new(FoodCatalogStatus.NoContent);
    }

    public Task<List<DatedFoodCount>> GetAllCounts(CancellationToken ct) =>
        db.ParticipantFoods.Where(o => !o.Participant.IsAnnulled && o.Quantity > 0 &&
                db.FoodServings.Any(s => s.Date == DateOnly.FromDateTime(o.Date) && s.FoodTypes.Any(t => t.Id == o.FoodTypeId)))
            .GroupBy(o => new { o.Date, o.FoodTypeId })
            .Select(g => new DatedFoodCount(g.Key.Date, g.Key.FoodTypeId, g.Sum(o => o.Quantity),
                g.Sum(o => o.Handouts.Count(h => h.UndoneAt == null))))
            .ToListAsync(ct);

    public async Task<FoodCatalogResult<IReadOnlyList<FoodServingCount>>> GetCounts(int id, CancellationToken ct)
    {
        var serving = await FoodOrders.GetServing(db, id, ct);
        if (serving is null) return new(FoodCatalogStatus.Missing, Code: "servingNotFound");
        var counts = await FoodOrders.ForServing(db, serving).AsNoTracking()
            .Select(order => new FoodServingCount(order.FoodTypeId, order.Quantity, order.Handouts.Count(h => h.UndoneAt == null)))
            .ToListAsync(ct);
        var byType = counts.ToLookup(row => row.FoodTypeId);
        return new(FoodCatalogStatus.Ok, serving.FoodTypes.Select(type => new FoodServingCount(type.Id, byType[type.Id].Sum(row => row.Ordered), byType[type.Id].Sum(row => row.HandedOut))).ToArray());
    }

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
        if (values is null || request.DescriptionDanish?.Length > 2000 || request.DescriptionEnglish?.Length > 2000) return false;
        food.Name = values.Name;
        food.NameEnglish = values.NameEnglish;
        food.Price = values.Price;
        food.MealPeriod = values.MealPeriod;
        food.Diet = values.Diet;
        if (request.DescriptionDanish is not null) food.DescriptionDanish = request.DescriptionDanish.Trim();
        if (request.DescriptionEnglish is not null) food.DescriptionEnglish = request.DescriptionEnglish.Trim();
        if (request.IsOfferedInSignup.HasValue) food.IsOfferedInSignup = request.IsOfferedInSignup.Value;
        return true;
    }

    private static FoodServingDto MapServing(FoodServing serving, DateTime now) => new(
        serving.Id, serving.Date, serving.MealPeriod, serving.StartsAt, serving.EndsAt,
        serving.FoodTypes.Select(type => type.Id).Order().ToArray(),
        DateOnly.FromDateTime(now) == serving.Date && TimeOnly.FromDateTime(now) >= serving.StartsAt && TimeOnly.FromDateTime(now) < serving.EndsAt
    );
    private static FoodTypeView MapType(FoodType food) => new(food.Id, food.Name, food.NameEnglish, food.Price, food.IsActive, food.MealPeriod, food.Diet,
        food.DescriptionDanish, food.DescriptionEnglish, food.IsOfferedInSignup);
}
