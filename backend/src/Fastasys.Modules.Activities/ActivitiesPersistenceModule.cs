using Fastasys.ApiService.Modules.Activities.Catalog;
using Fastasys.Modules.Activities.Programme;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.Modules.Activities.Wishes;
using Fastasys.Modules.Activities.JuniorSignup;
using Fastasys.Modules.Activities.Runs;
using Fastasys.ApiService.Modules.Activities.Artwork;
using Fastasys.ApiService.Modules.Activities.Settings;
using Fastasys.Modules.Activities.Persistence;
using Fastasys.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Modules.Activities;

public static class ActivitiesPersistenceModule
{
    public static IServiceCollection AddActivitiesPersistence(this IServiceCollection services) =>
        services.AddModuleDbContext<ActivitiesDbContext>(ActivitiesDbContext.HistoryTable, "ActivitiesFallback")
            .AddScoped<IActivityArtworkOperations, ActivityArtworkOperations>()
            .AddScoped<IProgrammePublicationOperations, ProgrammePublicationOperations>()
            .AddScoped<IActivitySettingsOperations, ActivitySettingsOperations>()
            .AddScoped<IActivityCatalogOperations, ActivityCatalogOperations>()
            .AddScoped<IActivityScheduleWrites, ActivityScheduleOperations>()
            .AddScoped<IActivityWishWrites, ActivityWishWrites>()
            .AddScoped<IJuniorSignupGroupOperations, JuniorSignupGroupOperations>()
            .AddScoped<IActivityRunWrites, ActivityRunWrites>();
}
