using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Food.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Food.Catalog;

internal sealed class FoodCatalog(FastasysDbContext db) : IFoodCatalog, IParticipantFoodPriceFacts
{
    public async Task<IReadOnlyList<FoodServingFact>> ReadSignupServingsAsync(CancellationToken ct)
    {
        var servings = await db.FoodServings.AsNoTracking().Include(s => s.FoodTypes)
            .OrderBy(s => s.Date).ThenBy(s => s.StartsAt).ThenBy(s => s.Id).ToListAsync(ct);
        return servings.Select(s => new FoodServingFact(s.Id, s.Date, s.MealPeriod, s.StartsAt, s.EndsAt,
            s.FoodTypes.Where(t => t.IsActive).OrderBy(t => t.Id)
                .Select(t => new FoodDishFact(t.Id, t.Name, t.NameEnglish, t.Price, t.MealPeriod, t.Diet)).ToList())).ToList();
    }

    public async Task<IReadOnlyList<FoodOrder>> ReadPricesAsync(int participantId, CancellationToken ct) =>
        await db.ParticipantFoods.AsNoTracking().Where(o => o.ParticipantId == participantId)
            .Select(o => new FoodOrder(o.Date, o.FoodTypeId, o.FoodType.Price, o.FoodType.MealPeriod, o.Quantity)).ToListAsync(ct);
}
