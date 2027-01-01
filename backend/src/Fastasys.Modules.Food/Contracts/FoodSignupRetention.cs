namespace Fastasys.ApiService.Modules.Food.Contracts;

/// <summary>Staff-only or retired allocations remain read-only during self-service. Lock the whole meal period
/// on that day so a participant cannot add a second dish alongside a staff allocation.</summary>
public static class FoodSignupRetention
{
    public static IReadOnlyList<FoodSignupOrderFact> Retained(IEnumerable<FoodSignupOrderFact> orders)
    {
        var existing = orders.Where(row => row.Order.Quantity > 0).ToArray();
        var locked = existing.Where(row => !row.IsOfferedInSignup && row.Order.MealPeriod.HasValue)
            .Select(row => (row.Order.Date.Date, row.Order.MealPeriod)).ToHashSet();
        return existing.Where(row => !row.IsOfferedInSignup || locked.Contains((row.Order.Date.Date, row.Order.MealPeriod)))
            .OrderBy(row => row.Order.Date).ThenBy(row => row.Order.FoodTypeId).ToArray();
    }
}
