using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.ApiService.Modules.Payments.Hosted;
using Fastasys.ApiService.Modules.Payments.Public;
using Fastasys.ApiService.Modules.Payments.Settlement;
using Fastasys.ApiService.ReadProjections.Payments;

namespace Fastasys.ApiService.Modules.Payments;

internal static class PaymentsModule
{
    public static IServiceCollection AddPaymentsModule(this IServiceCollection services)
    {
        services.AddOptions<PublicPaymentLinkOptions>().BindConfiguration(PublicPaymentLinkOptions.Section);
        services.AddOptions<OnlinePaymentPilotOptions>().BindConfiguration(OnlinePaymentPilotOptions.Section);
        services.AddOptions<ForeningLetPaymentOptions>().BindConfiguration(ForeningLetPaymentOptions.Section);
        services.AddHttpClient<IHostedPaymentProvider, ForeningLetPaymentProvider>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
            client.MaxResponseContentBufferSize = 2 * 1024 * 1024;
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false }).RemoveAllLoggers();

        return services.AddScoped<ParticipantPaymentWrites>()
            .AddScoped<IParticipantPaymentWrites>(sp => sp.GetRequiredService<ParticipantPaymentWrites>())
            .AddScoped<IPaymentLedgerFacts>(sp => sp.GetRequiredService<ParticipantPaymentWrites>())
            .AddScoped<IPaymentPriceFacts, ParticipantPrices>()
            .AddSingleton<PublicPaymentLinks>()
            .AddSingleton<IPublicPaymentLinkIssuer>(sp => sp.GetRequiredService<PublicPaymentLinks>());
    }
}
