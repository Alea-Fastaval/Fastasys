using Fastasys.ApiService.Modules.HeroForce.Availability;
using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Fastasys.Modules.HeroForce.Persistence;
using Fastasys.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Modules.HeroForce;

public static class HeroPersistenceModule
{
    public static IServiceCollection AddHeroPersistence(this IServiceCollection services) =>
        services.AddModuleDbContext<HeroDbContext>(HeroDbContext.HistoryTable, "HeroForceFallback")
            .AddScoped<IHeroAvailabilityEditor, HeroAvailabilityEditor>()
            .AddScoped<IHeroSignupWrites, HeroSignupWrites>()
            .AddScoped<IHeroParticipantRemoval, HeroSignupWrites>();
}
