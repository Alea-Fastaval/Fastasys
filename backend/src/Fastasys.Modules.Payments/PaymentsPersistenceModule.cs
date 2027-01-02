using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.Modules.Payments.Hosted;
using Fastasys.ApiService.Modules.Payments.Hosted;
using Fastasys.ApiService.Modules.Payments.Bank;
using Fastasys.Modules.Payments.Persistence;
using Fastasys.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Modules.Payments;

public static class PaymentsPersistenceModule
{
    public static IServiceCollection AddPaymentsPersistence(this IServiceCollection services)
    {
        services.AddOptions<ParticipantCheckoutOptions>().BindConfiguration(ParticipantCheckoutOptions.Section);
        services.AddOptions<OnlinePaymentPilotOptions>().BindConfiguration(OnlinePaymentPilotOptions.Section);
        services.AddOptions<ForeningLetPaymentOptions>().BindConfiguration(ForeningLetPaymentOptions.Section);
        services.AddHttpClient<IHostedPaymentProvider, ForeningLetPaymentProvider>(client =>
        {
            // The provider can take about 30–90 seconds to respond. Production checkout
            // runs in the durable worker, so allow a bounded slow call without blocking signup.
            client.Timeout = TimeSpan.FromSeconds(90);
            client.MaxResponseContentBufferSize = 2 * 1024 * 1024;
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false }).RemoveAllLoggers();

        return services.AddModuleDbContext<PaymentsDbContext>(PaymentsDbContext.HistoryTable, "PaymentsFallback")
            .AddScoped<IHostedPaymentOperations, HostedPaymentOperations>()
            .AddScoped<IHostedPaymentReconciliation, HostedPaymentReconciliation>()
            .AddScoped<IHostedPaymentReceiptDispatch, HostedPaymentReceiptDispatch>()
            .AddScoped<IHostedPaymentReview, HostedPaymentReview>()
            .AddScoped<IParticipantCheckoutQueue, ParticipantCheckoutQueue>()
            .AddScoped<ISignupRevisionFinanceSafety, SignupRevisionFinanceSafety>()
            .AddScoped<IBankPaymentLedger, BankPaymentLedger>();
    }
}
