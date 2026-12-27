using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Tests;

internal static class ParticipantModuleTestServices
{
    public static T Resolve<T>(FastasysDbContext db) where T : notnull
    {
        var services = new ServiceCollection().AddSingleton(db).AddFastasysModules();
        // Module providers hold only the externally owned test DbContext. Return the actual
        // registered provider rather than a stub; it is not itself disposable.
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<T>();
    }
}
