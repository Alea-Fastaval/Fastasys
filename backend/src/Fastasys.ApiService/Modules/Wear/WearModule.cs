using Fastasys.Modules.Wear;
using Fastasys.ApiService.Modules.Wear.Distribution;
using Fastasys.ApiService.Modules.Wear.Catalog;
using Fastasys.ApiService.Modules.Wear.Contracts;
using Fastasys.ApiService.Modules.Wear.Orders;

namespace Fastasys.ApiService.Modules.Wear;

internal static class WearModule
{
    internal static IServiceCollection AddWearModule(this IServiceCollection services) => services
        .AddWearPersistence()
        .AddScoped<IWearCatalog, WearCatalog>()
        .AddScoped<IWearOrderFacts, WearOrderFacts>()
        .AddScoped<WearHandoutOperations>();
}
