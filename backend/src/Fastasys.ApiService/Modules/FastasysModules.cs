using Fastasys.ApiService.ReadProjections.Participants;
using Fastasys.ApiService.ReadProjections.Dashboard;
using Fastasys.Modules.Boardgames.Contracts;
using Fastasys.ApiService.Workflows.RoomLodging;
using Fastasys.Persistence;
using Fastasys.Modules.Outlets;
using Fastasys.Modules.Voting;
using Fastasys.ApiService.Modules.Outlets.Access;
using Fastasys.ApiService.Modules.Outlets.Contracts;
using Fastasys.ApiService.Data;
using Microsoft.EntityFrameworkCore;
using Fastasys.Modules.AnnualCalendar;
using Fastasys.Modules.Boardgames;
using Fastasys.Modules.Communications;
using Fastasys.ApiService.Modules.Communications.Feedback;
using Fastasys.ApiService.Modules.Finance;
using Fastasys.ApiService.Modules.OrganizerAreas;
using Fastasys.ApiService.Modules.Payments;
using Fastasys.ApiService.Modules.Signup;
using Fastasys.ApiService.Modules.Lodging;
using Fastasys.ApiService.Modules.Wear;
using Fastasys.ApiService.Modules.Activities;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.ReadProjections.Signup;
using Fastasys.ApiService.Modules.Food;
using Fastasys.ApiService.Modules.HeroForce;
using Fastasys.ApiService.Modules.Participants;
using Fastasys.ApiService.Modules.Rooms;
using Fastasys.ApiService.Modules.Tickets;
using Fastasys.ApiService.Workflows.Programme;

namespace Fastasys.ApiService.Modules;

public static class FastasysModules
{
    // One composition surface for the API, with module-owned registrations.
    public static IServiceCollection AddFastasysModules(this IServiceCollection services) =>
        services.AddScoped<IRoomLodgingWriteScope, RoomLodgingWriteScope>()
            .AddActivitiesModule()
            .AddScoped<JuniorSignupDayFacts>()
            .AddScoped<IJuniorSignupDaySettings>(provider => provider.GetRequiredService<JuniorSignupDayFacts>())
            .AddScoped<Fastasys.ApiService.Modules.Signup.Forms.IJuniorSignupSettingsGuard>(provider => provider.GetRequiredService<JuniorSignupDayFacts>())
            .AddHeroForceModule()
            .AddRoomsModule()
            .AddParticipantsModule()
            .AddDashboardLiveUpdates()
            .AddTicketsModule()
            .AddFoodModule()
            .AddWearModule()
            .AddLodgingModule()
            .AddSignupModule()
            .AddPaymentsModule()
            .AddOrganizerAreasModule()
            .AddFinanceModule()
            .AddScoped<IOutletUsers, OutletUsers>()
            .AddAnnualCalendarModule()
            .AddScoped<IBoardgameBorrowers, BoardgameBorrowerFacts>()
            .AddBoardgamesModule()
            .AddCommunicationsModule()
            .AddStaffFeedbackRateLimit()
            .AddOutletsModule()
            .AddVotingModule()
            .AddScoped<ProgrammeConflicts>();

    // The deployed migration job and development startup share this explicit order.
    public static async Task MigrateDatabaseAsync(this IServiceProvider services, CancellationToken ct = default)
    {
        await services.GetRequiredService<FastasysDbContext>().Database.MigrateAsync(ct);
        await services.MigrateModulesAsync(ct);
    }
}
