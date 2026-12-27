using Fastasys.ApiService.Modules.Food.Contracts;

namespace Fastasys.ApiService.Modules.Food.Domain;

public sealed record FoodTypeValues(string Name, string NameEnglish, decimal Price, MealPeriod MealPeriod, FoodDiet Diet);

public static class FoodCatalogRules
{
    public static FoodTypeValues? Normalize(string? name, string? nameEnglish, decimal? requestedPrice, MealPeriod? mealPeriod, FoodDiet? foodDiet)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(nameEnglish) ||
            requestedPrice is not decimal price || price < 0 || price != decimal.Round(price, 2) ||
            mealPeriod is not MealPeriod period || !Enum.IsDefined(period) ||
            foodDiet is not FoodDiet diet || !Enum.IsDefined(diet)) return null;
        return new(name.Trim(), nameEnglish.Trim(), price, period, diet);
    }

    public static bool ValidWindow(TimeOnly starts, TimeOnly ends) => ends > starts;
}
