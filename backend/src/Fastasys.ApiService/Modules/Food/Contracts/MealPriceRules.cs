namespace Fastasys.ApiService.Modules.Food.Contracts;

public sealed record FoodOrder(DateTime Date, int FoodTypeId, decimal Price, MealPeriod? MealPeriod, int Quantity);

public static class MealPriceRules
{
    // With Økonomisk støtte the first 2 breakfasts and the first 2 dinners are free (Deltagere::calcFood)
    public const int FreeBreakfasts = 2;
    public const int FreeDinners = 2;

    // A food order: Quantity portions of a food type on a day
    // calcFood: every portion costs its food type's price, in date order. A portion with a price of 0 or less is
    // skipped and uses no free meal. With Økonomisk støtte the first FreeBreakfasts breakfast portions and the first
    // FreeDinners dinner portions are free.
    // - the previous system's meals had a time, and a meal before 10 was a breakfast (Madtider::isBreakfast), one at 16 or later a
    //   dinner (isDinner). Main's orders have only a day, so the food type's MealPeriod says it; a food type without
    //   one is neither (agreed 2026-12-05).
    // - An the previous system meal was one portion. A Fastasys order has Quantity portions, each counted like an the previous system meal; the
    //   Madbørs moves portions between orders, so the buyer pays for a bought portion and the seller no longer does
    //   (agreed 2026-12-05).
    // - the previous system left the order of meals at the same time open; here it is by food type id.
    public static decimal Food(IEnumerable<FoodOrder> orders, bool financialSupport) =>
        FoodPrices(orders.ToList(), financialSupport).Prices.Sum();

    // What each order costs under the rules of Food, in the order given, and the free meals left over. The signup shows
    // a price per order (the previous system's applySignup gave the free meals to the meals in the order they were sent; here they
    // go by date like Food, so the breakdown and the participant page agree).
    public static (IReadOnlyList<decimal> Prices, int FreeBreakfastsLeft, int FreeDinnersLeft) FoodPrices(
        IReadOnlyList<FoodOrder> orders,
        bool financialSupport
    )
    {
        var freeBreakfasts = financialSupport ? FreeBreakfasts : 0;
        var freeDinners = financialSupport ? FreeDinners : 0;
        var prices = new decimal[orders.Count];

        var byDate = Enumerable
            .Range(0, orders.Count)
            .OrderBy(i => orders[i].Date)
            .ThenBy(i => orders[i].FoodTypeId);
        foreach (var index in byDate)
        {
            var order = orders[index];
            if (order.Price <= 0)
            {
                continue;
            }

            for (var portion = 0; portion < order.Quantity; portion++)
            {
                if (order.MealPeriod == MealPeriod.Breakfast && freeBreakfasts > 0)
                {
                    freeBreakfasts--;
                }
                else if (order.MealPeriod == MealPeriod.Dinner && freeDinners > 0)
                {
                    freeDinners--;
                }
                else
                {
                    prices[index] += order.Price;
                }
            }
        }

        return (prices, freeBreakfasts, freeDinners);
    }
}
