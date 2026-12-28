using Fastasys.Modules.Signup.Persistence;
using Fastasys.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Modules.Signup;

public static class SignupPersistenceModule
{
    public static IServiceCollection AddSignupPersistence(this IServiceCollection services) =>
        services.AddModuleDbContext<SignupDbContext>(SignupDbContext.HistoryTable, "SignupFallback")
            .AddScoped(provider => new SignupFormData(provider.GetRequiredService<SignupDbContext>()));
}
