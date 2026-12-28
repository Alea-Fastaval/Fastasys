using Fastasys.Modules.Signup;
using Fastasys.ApiService.Modules.Food.Contracts;
using Microsoft.Extensions.Configuration;
using Fastasys.ApiService.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Tests;

public sealed class TestWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly string databaseName = $"FastasysTest_{Guid.NewGuid():N}";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
            new Dictionary<string, string?> { ["Testing:DatabaseName"] = databaseName }));
        // Change only the test database name; keep the API's actual DbContext configuration
        // (including interceptors) and let explicit PostgreSQL hosts override it as before.
        builder.ConfigureTestServices(services =>
        {
            services.AddDbContext<FastasysDbContext>(options => options.UseInMemoryDatabase(databaseName));
            services.AddScoped(provider => new SignupFormData(provider.GetRequiredService<FastasysDbContext>()));
            InMemoryTicketAssignmentWrites.Register(services);
            services.AddScoped<IFoodSignupWrites, InMemoryFoodSignupWrites>();
            InMemoryWearWrites.Register(services);
            InMemoryHeroWrites.Register(services);
            ActivityWishTestServices.Register(services);
            ActivityRunTestServices.Register(services);
            ParticipantCoreTestServices.Register(services);
            SignupSubmissionTestServices.Register(services);
            ParticipantDocumentTestServices.Register(services);
            InMemoryProfileStore.Register(services);
        });
    }
}
