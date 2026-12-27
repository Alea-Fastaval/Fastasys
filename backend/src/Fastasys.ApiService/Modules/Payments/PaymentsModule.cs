using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.ApiService.Modules.Payments.Mock;
using Fastasys.ApiService.Modules.Payments.Settlement;
using Fastasys.ApiService.ReadProjections.Payments;

namespace Fastasys.ApiService.Modules.Payments;

internal static class PaymentsModule
{
    public static IServiceCollection AddPaymentsModule(this IServiceCollection services) =>
        services.AddSingleton<IMockPaymentService, MockPaymentService>()
            .AddScoped<ParticipantPaymentWrites>()
            .AddScoped<IParticipantPaymentWrites>(sp => sp.GetRequiredService<ParticipantPaymentWrites>())
            .AddScoped<IPaymentLedgerFacts>(sp => sp.GetRequiredService<ParticipantPaymentWrites>())
            .AddScoped<IPaymentPriceFacts, ParticipantPrices>();
}
