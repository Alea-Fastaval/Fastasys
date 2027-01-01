namespace Fastasys.ApiService.Modules.Food.Contracts;

public record FoodDishFact(int Id, string NameDanish, string NameEnglish, decimal Price, MealPeriod? MealPeriod, FoodDiet? Diet,
    string DescriptionDanish = "", string DescriptionEnglish = "");
public record FoodSignupOrderFact(FoodOrder Order, string NameDanish, string NameEnglish, bool IsOfferedInSignup);
public record FoodServingFact(int Id, DateOnly Date, MealPeriod MealPeriod, TimeOnly StartsAt, TimeOnly EndsAt, IReadOnlyList<FoodDishFact> Dishes);

public interface IFoodCatalog
{
    Task<IReadOnlyList<FoodServingFact>> ReadSignupServingsAsync(CancellationToken ct);
    Task<IReadOnlyList<FoodSignupOrderFact>> ReadRetainedSignupOrdersAsync(int participantId, CancellationToken ct);
}
