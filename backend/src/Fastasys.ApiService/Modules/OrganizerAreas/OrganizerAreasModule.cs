using Fastasys.ApiService.Modules.OrganizerAreas.Catalog;
using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
using Fastasys.ApiService.ReadProjections.OrganizerAreas;
using Fastasys.Modules.OrganizerAreas;

namespace Fastasys.ApiService.Modules.OrganizerAreas;

internal static class OrganizerAreasModule
{
    public static IServiceCollection AddOrganizerAreasModule(this IServiceCollection services) =>
        services.AddOrganizerAreasPersistence()
            .AddScoped<IOrganizerAreaPeople, OrganizerAreaPeople>()
            .AddScoped<IOrganizerAreaFacts, OrganizerAreaFacts>()
            .AddScoped<IAreaUsageFacts, AreaUsageFacts>();
}
