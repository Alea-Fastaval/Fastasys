using Fastasys.ApiService.Modules.HeroForce.Shifts;
using Fastasys.ApiService.Modules.HeroForce.AssignParticipant;
using Fastasys.ApiService.Modules.HeroForce.Coordination;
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
            .AddScoped<IHeroParticipantRemoval, HeroSignupWrites>()
            .AddScoped<IHeroYearResetWrites, HeroSignupWrites>()
            .AddScoped<HeroShiftContextScope>()
            .AddScoped<AssignParticipant, AssignParticipantOperations>()
            .AddScoped<UpdateHeroShift, UpdateHeroShiftOperations>()
            .AddScoped<IHeroShiftOperations, HeroShiftOperations>()
            .AddScoped<IHeroStaffingOperations, HeroStaffingOperations>();
    public static async Task SeedDemoHeroShiftsAsync(this IServiceProvider provider)
    {
        var db = provider.GetRequiredService<HeroDbContext>();
        var category = new HeroForceCategory { Name = "Info Desk", Description = "Information desk and check-in shifts", ColorHex = "#3f51b5" };
        db.HeroForceShifts.Add(new HeroForceShift
        {
            Category = category,
            Title = "Info Desk Morning Shift",
            Description = "Help participants check in and answer questions.",
            StartTime = DateTime.UtcNow.AddDays(1).AddHours(8),
            EndTime = DateTime.UtcNow.AddDays(1).AddHours(12),
            MaxParticipants = 2,
        });
        await db.SaveChangesAsync();
    }
}
