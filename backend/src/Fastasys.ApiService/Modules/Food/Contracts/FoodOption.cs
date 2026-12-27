namespace Fastasys.ApiService.Modules.Food.Contracts;

// A food type on a serving (main's model: a day and meal period with the food types served)
public sealed record FoodOption(int FoodTypeId, decimal Price, MealPeriod? MealPeriod);

public sealed record ServingOption(int Id, DateOnly Date, IReadOnlyDictionary<int, FoodOption> FoodTypes);
