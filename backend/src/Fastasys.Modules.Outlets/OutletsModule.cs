using Fastasys.Modules.Outlets.Persistence;
using Fastasys.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Fastasys.ApiService.Modules.Outlets.History;
using Fastasys.ApiService.Modules.Outlets.Contracts;
using Fastasys.ApiService.Modules.Outlets.Membership;

namespace Fastasys.Modules.Outlets;

public static class OutletsModule
{
    public static IServiceCollection AddOutletsModule(this IServiceCollection services) =>
        services.AddModuleDbContext<OutletsDbContext>(OutletsDbContext.HistoryTable, "OutletsFallback")
            .AddScoped<IOutletOperations, OutletOperations>()
            .AddScoped<IOutletMembershipFacts, OutletMembershipFacts>()
            .AddScoped<OutletSalesHistory>()
            .AddScoped<IOutletAccountingFacts>(sp => sp.GetRequiredService<OutletSalesHistory>())
            .AddScoped<IOutletSalesHistory>(sp => sp.GetRequiredService<OutletSalesHistory>());
}
