using Fastasys.ApiService.Modules.OrganizerAreas.Catalog;
using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
using Fastasys.ApiService.ReadProjections.OrganizerAreas;

namespace Fastasys.ApiService.Modules.OrganizerAreas;

internal static class OrganizerAreasModule
{
    public static IServiceCollection AddOrganizerAreasModule(this IServiceCollection services) =>
        services.AddScoped<IOrganizerAreaFacts, OrganizerAreaFacts>()
            .AddScoped<IAreaUsageFacts, AreaUsageFacts>();
}
