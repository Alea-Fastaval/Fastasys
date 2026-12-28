using Fastasys.ApiService.Modules.Food.Catalog;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Food.Distribution;
using Fastasys.ApiService.Modules.Food.Orders;
using Fastasys.Modules.Food.Persistence;
using Fastasys.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Modules.Food;

public static class FoodPersistenceModule
{
    public static IServiceCollection AddFoodPersistence(this IServiceCollection services) =>
        services.AddModuleDbContext<FoodDbContext>(FoodDbContext.HistoryTable, "FoodFallback")
            .AddScoped<IFoodAdministration, FoodAdministration>()
            .AddScoped<IPortionOperations, PortionOperations>()
            .AddScoped<IReplaceParticipantOrders, ReplaceParticipantOrders>()
            .AddScoped<IServingOrderOperations, ServingOrderOperations>()
            .AddScoped<IFoodSignupWrites, FoodSignupWrites>();

    public static async Task SeedDemoFoodAsync(this IServiceProvider services)
    {
        var db = services.GetRequiredService<FoodDbContext>();
        db.FoodTypes.AddRange(
            new FoodType { Name = "Morgenmad", NameEnglish = "Breakfast", Price = 45.00m, IsActive = true, MealPeriod = MealPeriod.Breakfast, Diet = FoodDiet.Standard },
            new FoodType { Name = "Aftensmad (Kød)", NameEnglish = "Dinner (Meat)", Price = 85.00m, IsActive = true, MealPeriod = MealPeriod.Dinner, Diet = FoodDiet.Standard },
            new FoodType { Name = "Aftensmad (Vegansk)", NameEnglish = "Dinner (Vegan)", Price = 85.00m, IsActive = true, MealPeriod = MealPeriod.Dinner, Diet = FoodDiet.Vegan });
        await db.SaveChangesAsync();
    }
}
