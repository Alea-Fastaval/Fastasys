using Fastasys.ApiService.Modules.Food.Catalog;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Food.Distribution;
using Fastasys.ApiService.Modules.Food.Orders;

namespace Fastasys.ApiService.Modules.Food;

internal static class FoodModule
{
    public static IServiceCollection AddFoodModule(this IServiceCollection services) => services
        .AddScoped<IFoodCatalog, FoodCatalog>()
        .AddScoped<IParticipantFoodPriceFacts, FoodCatalog>()
        .AddScoped<IFoodSignupWrites, FoodSignupWrites>()
        .AddScoped<PortionOperations>()
        .AddScoped<ReplaceParticipantOrders>()
        .AddScoped<ServingOrderOperations>();
}
