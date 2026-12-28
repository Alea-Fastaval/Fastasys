namespace Fastasys.ApiService.Modules.Food.Contracts;

public record FoodDishFact(int Id, string NameDanish, string NameEnglish, decimal Price, MealPeriod? MealPeriod, FoodDiet? Diet);
public record FoodServingFact(int Id, DateOnly Date, MealPeriod MealPeriod, TimeOnly StartsAt, TimeOnly EndsAt, IReadOnlyList<FoodDishFact> Dishes);

public interface IFoodCatalog
{
    Task<IReadOnlyList<FoodServingFact>> ReadSignupServingsAsync(CancellationToken ct);
}
