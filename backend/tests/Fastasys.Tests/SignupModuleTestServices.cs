using Fastasys.ApiService.Modules.Food.Contracts;
using System.Data.Common;
using Fastasys.Modules.Payments.Hosted;
using Fastasys.Modules.Payments.Persistence;
using Microsoft.EntityFrameworkCore;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules;
using Fastasys.ApiService.Modules.Payments.Contracts;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Fastasys.ApiService.Modules.Signup.Confirmation;
using Fastasys.ApiService.Modules.Signup.Public;
using Fastasys.ApiService.Services;
using Fastasys.ApiService.Workflows.Signup;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Fastasys.Tests;

internal static class SignupModuleTestServices
{
    // Use real registered scoped operations and the same externally owned DbContext, clock and password guard.
    // The test can deliberately omit the quote capability or held-mail option, just like before.
    internal static SignupController Create(FastasysDbContext db, IOptions<ConventionOptions> convention, TimeProvider clock,
        SignupPasswordGuard guard, IOptions<SignupConfirmationMailOptions>? record = null, SignupQuoteAccess? quoteAccess = null, IPublicPaymentLinkIssuer? paymentLinks = null, IParticipantCheckoutQueue? checkoutQueue = null, SignupConfirmationCapture? capture = null)
    {
        var services = new ServiceCollection().AddSingleton(db).AddSingleton(convention).AddSingleton(clock)
            .AddSingleton(guard).AddSingleton<ILogger<SignupController>>(NullLogger<SignupController>.Instance)
            .AddFastasysModules();
        ActivityWishTestServices.Register(services);
        ActivityRunTestServices.Register(services);
        ParticipantCoreTestServices.Register(services);
        SignupSubmissionTestServices.Register(services);
        if (!db.Database.IsRelational())
        {
            InMemoryTicketAssignmentWrites.Register(services);
            services.AddScoped<IFoodSignupWrites, InMemoryFoodSignupWrites>();
            InMemoryWearWrites.Register(services);
            InMemoryHeroWrites.Register(services);
        }
        // Direct slice tests provide only a raw DbContext, not a web host or a Data Protection key ring.
        // Reusable-link authentication is tested through the real PostgreSQL WebApplicationFactory host.
        services.RemoveAll<SignupParticipantAccess>();
        services.RemoveAll<SignupConfirmationCapture>();
        if (capture != null) services.AddSingleton(capture);
        // Test slice provider is intentionally not a web host and is disposed after constructing the controller.
        // Create the real finance owner per call using the test's own PostgreSQL connection configuration.
        RegisterFinanceSafety(services, db);
        services.RemoveAll<IParticipantCheckoutQueue>();
        if (checkoutQueue != null) services.AddSingleton(checkoutQueue);
        services.RemoveAll<IPublicPaymentLinkIssuer>();
        if (paymentLinks != null) services.AddSingleton(paymentLinks);
        if (record != null) services.AddSingleton(record);
        if (quoteAccess != null) services.AddSingleton(quoteAccess);
        using var provider = services.BuildServiceProvider();
        return ActivatorUtilities.CreateInstance<SignupController>(provider);
    }

    internal static void RegisterFinanceSafety(IServiceCollection services, FastasysDbContext db)
    {
        services.RemoveAll<ISignupRevisionFinanceSafety>();
        services.AddSingleton<ISignupRevisionFinanceSafety>(new FinanceSafetyForTest(db));
    }

    private sealed class FinanceSafetyForTest(FastasysDbContext db) : ISignupRevisionFinanceSafety
    {
        public async Task<bool> CanReduceUnpaidSignupAsync(int participantId, DbTransaction? transaction, CancellationToken ct)
        {
            if (!db.Database.IsNpgsql()) return false;
            await using var owner = new PaymentsDbContext(new DbContextOptionsBuilder<PaymentsDbContext>()
                .UseNpgsql(db.Database.GetConnectionString()).Options);
            return await new SignupRevisionFinanceSafety(owner).CanReduceUnpaidSignupAsync(participantId, transaction, ct);
        }
    }
}
