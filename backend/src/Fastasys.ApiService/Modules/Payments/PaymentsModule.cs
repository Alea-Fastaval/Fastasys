using Fastasys.ApiService.Workflows.Payments;
using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.Modules.Payments;
using Fastasys.ApiService.Modules.Payments.Public;
using Fastasys.ApiService.Modules.Payments.Settlement;
using Fastasys.ApiService.ReadProjections.Payments;

namespace Fastasys.ApiService.Modules.Payments;

internal static class PaymentsModule
{
    public static IServiceCollection AddPaymentsModule(this IServiceCollection services)
    {
        services.AddOptions<PublicPaymentLinkOptions>().BindConfiguration(PublicPaymentLinkOptions.Section);
        return services.AddPaymentsPersistence().AddScoped<ParticipantPaymentWrites>()
            .AddScoped<IPaymentLedgerFacts>(sp => sp.GetRequiredService<ParticipantPaymentWrites>())
            .AddScoped<IPaymentPriceFacts, ParticipantPrices>()
            .AddScoped<ParticipantCheckoutFacts>()
            .AddScoped<ParticipantCheckoutProcessor>()
            .AddHostedService<ParticipantCheckoutWorker>()
            .AddScoped<HostedPaymentReconciliationProcessor>()
            .AddHostedService<HostedPaymentReconciliationWorker>()
            .AddScoped<PaymentReceiptCapture>()
            .AddScoped<HostedPaymentReceiptProcessor>()
            .AddHostedService<HostedPaymentReceiptWorker>()
            .AddSingleton<PublicPaymentLinks>()
            .AddSingleton<IPublicPaymentLinkIssuer>(sp => sp.GetRequiredService<PublicPaymentLinks>());
    }
}
