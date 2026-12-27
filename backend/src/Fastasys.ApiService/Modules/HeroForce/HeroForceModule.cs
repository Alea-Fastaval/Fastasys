using AssignmentOperation = Fastasys.ApiService.Modules.HeroForce.AssignParticipant.AssignParticipant;
using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Fastasys.ApiService.Modules.HeroForce.Availability;

namespace Fastasys.ApiService.Modules.HeroForce;

internal static class HeroForceModule
{
    public static IServiceCollection AddHeroForceModule(this IServiceCollection services) =>
        services.AddScoped<AssignmentOperation>()
            .AddScoped<IHeroParticipantRemoval, HeroParticipantRemoval>()
            .AddScoped<IHeroSignupWrites, HeroSignupWrites>()
            .AddScoped<IHeroAvailabilityFacts, HeroAvailabilityFacts>();
}
