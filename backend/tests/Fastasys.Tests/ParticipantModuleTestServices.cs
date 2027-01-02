using Fastasys.ApiService.Modules.Food.Contracts;
using Microsoft.EntityFrameworkCore;
using Fastasys.Modules.Finance.Persistence;
using Microsoft.Extensions.Options;
using Fastasys.ApiService.Services;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Tests;

internal static class ParticipantModuleTestServices
{
    public static T Resolve<T>(FastasysDbContext db, IOptions<ConventionOptions>? convention = null, FinanceDbContext? finance = null) where T : notnull
    {
        var services = new ServiceCollection().AddSingleton(db).AddSingleton(convention ?? Options.Create(new ConventionOptions())).AddFastasysModules();
        ActivityWishTestServices.Register(services);
        ActivityRunTestServices.Register(services);
        ParticipantCoreTestServices.Register(services);
        ParticipantDocumentTestServices.Register(services);
        SignupModuleTestServices.RegisterFinanceSafety(services, db);
        if (!db.Database.IsRelational())
        {
            InMemoryProfileStore.Register(services);
            InMemoryTicketAssignmentWrites.Register(services);
            services.AddScoped<IFoodSignupWrites, InMemoryFoodSignupWrites>();
            InMemoryWearWrites.Register(services);
            InMemoryHeroWrites.Register(services);
        }
        if (finance is not null) services.AddSingleton(finance);
        // Module providers hold only the externally owned test DbContext. Return the actual
        // registered provider rather than a stub; it is not itself disposable.
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<T>();
    }
}
