using Fastasys.Modules.Lodging;
using Fastasys.ApiService.Modules.Lodging.Assignments;
using Fastasys.ApiService.Modules.Lodging.Contracts;
using Fastasys.ApiService.Modules.Lodging.Groups;
using Fastasys.ApiService.Modules.Lodging.Planning;

namespace Fastasys.ApiService.Modules.Lodging;

internal static class LodgingModule
{
    internal static IServiceCollection AddLodgingModule(this IServiceCollection services) => services.AddLodgingPersistence()
        .AddScoped<LodgingQueries>()
        .AddScoped<ILodgingReadFacts>(provider => provider.GetRequiredService<LodgingQueries>())
        .AddScoped<ILodgingPlanningFacts>(provider => provider.GetRequiredService<LodgingQueries>());
}
