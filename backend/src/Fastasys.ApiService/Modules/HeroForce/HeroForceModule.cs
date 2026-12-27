using AssignmentOperation = Fastasys.ApiService.Modules.HeroForce.AssignParticipant.AssignParticipant;

namespace Fastasys.ApiService.Modules.HeroForce;

internal static class HeroForceModule
{
    public static IServiceCollection AddHeroForceModule(this IServiceCollection services) =>
        services.AddScoped<AssignmentOperation>();
}
