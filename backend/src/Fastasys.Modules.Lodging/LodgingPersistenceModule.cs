using Fastasys.ApiService.Modules.Lodging.Assignments;
using Fastasys.ApiService.Modules.Lodging.Groups;
using Fastasys.Modules.Lodging.Persistence;
using Fastasys.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Modules.Lodging;

public static class LodgingPersistenceModule
{
    public static IServiceCollection AddLodgingPersistence(this IServiceCollection services) =>
        services.AddModuleDbContext<LodgingDbContext>(LodgingDbContext.HistoryTable, "LodgingFallback")
            .AddScoped<LodgingContextScope>()
            .AddScoped<SaveLodgingAssignments, SaveLodgingAssignmentsOperations>()
            .AddScoped<ApplyDefaultLodging, ApplyDefaultLodgingOperations>()
            .AddScoped<ChangeLodgingGroup, ChangeLodgingGroupOperations>();
}
