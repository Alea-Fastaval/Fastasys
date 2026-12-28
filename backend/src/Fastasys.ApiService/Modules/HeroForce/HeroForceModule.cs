using AssignmentOperation = Fastasys.ApiService.Modules.HeroForce.AssignParticipant.AssignParticipant;
using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Fastasys.ApiService.Modules.HeroForce.Availability;
using Fastasys.ApiService.Modules.HeroForce.Coordination;
using Fastasys.ApiService.Workflows.Programme;

namespace Fastasys.ApiService.Modules.HeroForce;

internal static class HeroForceModule
{
    public static IServiceCollection AddHeroForceModule(this IServiceCollection services) =>
        services.AddScoped<AssignmentOperation>()
            .AddScoped<UpdateHeroShift>()
            .AddScoped<HeroShiftAttendance>()
            .AddScoped<IHeroAssignmentPeriods, HeroShiftFacts>()
            .AddScoped<IHeroShiftFacts, HeroShiftFacts>()
            .AddScoped<IHeroParticipantRemoval, HeroParticipantRemoval>()
            .AddScoped<IHeroSignupWrites, HeroSignupWrites>()
            .AddScoped<IHeroAvailabilityFacts, HeroAvailabilityFacts>();
}
