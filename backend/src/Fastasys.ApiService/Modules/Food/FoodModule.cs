using Fastasys.Modules.Food;
using Fastasys.ApiService.Modules.Food.Catalog;
using Fastasys.ApiService.Modules.Food.Contracts;

namespace Fastasys.ApiService.Modules.Food;

internal static class FoodModule
{
    public static IServiceCollection AddFoodModule(this IServiceCollection services) => services
        .AddFoodPersistence()
        .AddScoped<IFoodCatalog, FoodCatalog>()
        .AddScoped<IParticipantFoodPriceFacts, FoodCatalog>();
}
