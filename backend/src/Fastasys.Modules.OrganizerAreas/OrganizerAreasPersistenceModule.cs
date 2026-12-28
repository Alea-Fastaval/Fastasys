using Fastasys.ApiService.Modules.OrganizerAreas.Catalog;
using Fastasys.Modules.OrganizerAreas.Persistence;
using Fastasys.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Modules.OrganizerAreas;

public static class OrganizerAreasPersistenceModule
{
    public static IServiceCollection AddOrganizerAreasPersistence(this IServiceCollection services) =>
        services.AddModuleDbContext<OrganizerAreasDbContext>(OrganizerAreasDbContext.HistoryTable, "OrganizerAreasFallback")
            .AddScoped<IOrganizerAreaCatalog, OrganizerAreaCatalog>();
}
