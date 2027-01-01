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
            s.FoodTypes.Where(t => t.IsActive && t.IsOfferedInSignup).OrderBy(t => t.Id)
                .Select(t => new FoodDishFact(t.Id, t.Name, t.NameEnglish, t.Price, t.MealPeriod, t.Diet, t.DescriptionDanish, t.DescriptionEnglish)).ToList())).ToList();
    }

    public async Task<IReadOnlyList<FoodSignupOrderFact>> ReadRetainedSignupOrdersAsync(int participantId, CancellationToken ct) =>
        FoodSignupRetention.Retained(await db.ParticipantFoods.AsNoTracking().Where(o => o.ParticipantId == participantId && o.Quantity > 0)
            .Select(o => new FoodSignupOrderFact(new FoodOrder(o.Date, o.FoodTypeId, o.FoodType.Price, o.FoodType.MealPeriod, o.Quantity),
                o.FoodType.Name, o.FoodType.NameEnglish, o.FoodType.IsActive && o.FoodType.IsOfferedInSignup)).ToListAsync(ct));

    public async Task<IReadOnlyList<FoodAccountingFact>> ReadAccountingAsync(CancellationToken ct)
    {
        var charges = new List<FoodAccountingFact>();
        var foodOrders = await db.ParticipantFoods.AsNoTracking()
            .Where(o => !o.Participant.IsAnnulled)
            .Select(o => new FoodCharge(o.ParticipantId, o.Participant.FinancialSupport, o.FoodType.Name,
                o.FoodType.NameEnglish, new FoodOrder(
                    o.Date, o.FoodTypeId, o.FoodType.Price, o.FoodType.MealPeriod, o.Quantity
                )
            )).ToListAsync(ct);

        foreach (var group in foodOrders.GroupBy(order => order.ParticipantId))
        {
            var orders = group.ToArray();
            var net = MealPriceRules.FoodPrices(orders.Select(o => o.Order).ToArray(), orders[0].FinancialSupport).Prices;
            for (var i = 0; i < orders.Length; i++)
            {
                var row = orders[i];
                var gross = Math.Max(0, row.Order.Price) * row.Order.Quantity;
                var discount = gross > net[i] ? gross - net[i] : 0;
                charges.Add(new(row.Name, row.NameEnglish, row.Order.Quantity, gross,
                    discount > 0 ? (int)(discount / row.Order.Price) : 0, discount));
            }
        }

        return charges;
    }

    private sealed record FoodCharge(int ParticipantId, bool FinancialSupport, string Name, string? NameEnglish, FoodOrder Order);

    public async Task<IReadOnlyDictionary<int, decimal>> ReadActiveChargesAsync(IReadOnlySet<int> financialSupport, CancellationToken ct)
    {
        var rows = await db.ParticipantFoods.AsNoTracking().Where(o => !o.Participant.IsAnnulled)
            .Select(o => new { o.ParticipantId, Food = new FoodOrder(o.Date, o.FoodTypeId, o.FoodType.Price, o.FoodType.MealPeriod, o.Quantity) }).ToListAsync(ct);
        return rows.GroupBy(o => o.ParticipantId)
            .ToDictionary(g => g.Key, g => MealPriceRules.Food(g.Select(o => o.Food), financialSupport.Contains(g.Key)));
    }

    public async Task<IReadOnlyList<FoodOrder>> ReadPricesAsync(int participantId, CancellationToken ct) =>
        await db.ParticipantFoods.AsNoTracking().Where(o => o.ParticipantId == participantId)
            .Select(o => new FoodOrder(o.Date, o.FoodTypeId, o.FoodType.Price, o.FoodType.MealPeriod, o.Quantity)).ToListAsync(ct);
}
