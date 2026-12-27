using Fastasys.ApiService.Modules.Wear.Distribution;
using Fastasys.ApiService.Modules.Wear.Catalog;
using Fastasys.ApiService.Modules.Wear.Contracts;
using Fastasys.ApiService.Modules.Wear.Orders;

namespace Fastasys.ApiService.Modules.Wear;

internal static class WearModule
{
    internal static IServiceCollection AddWearModule(this IServiceCollection services) => services
        .AddScoped<IWearCatalog, WearCatalog>()
        .AddScoped<IWearSignupWrites, WearSignupWrites>()
        .AddScoped<IWearOrderFacts, WearOrderFacts>()
        .AddScoped<ReplaceWearOrders>()
        .AddScoped<WearHandoutOperations>();
}
