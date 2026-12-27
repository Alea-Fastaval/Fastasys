using Fastasys.ApiService.Modules.Outlets.History;
using Fastasys.ApiService.Modules.Outlets.Contracts;
using Fastasys.ApiService.Modules.Outlets.Membership;

namespace Fastasys.ApiService.Modules.Outlets;

internal static class OutletsModule
{
    public static IServiceCollection AddOutletsModule(this IServiceCollection services) =>
        services.AddScoped<IOutletMembershipFacts, OutletMembershipFacts>()
            .AddScoped<OutletSalesHistory>()
            .AddScoped<IOutletAccountingFacts>(sp => sp.GetRequiredService<OutletSalesHistory>())
            .AddScoped<IOutletSalesHistory>(sp => sp.GetRequiredService<OutletSalesHistory>());
}
