using Microsoft.Extensions.Hosting;

namespace Fastasys.ApiService.Modules.Payments.Hosted;

public sealed class ParticipantCheckoutOptions
{
    public const string Section = "ParticipantCheckout";
    public bool Enabled { get; set; }
    public bool ProductionApproved { get; set; }
    public bool EnableVerifiedReconciliation { get; set; }
    public bool IsolatedTestDatabaseConfirmed { get; set; }
    public bool IsolatedTestAccountConfirmed { get; set; }
    public string ActiveProvider { get; set; } = ForeningLetPaymentProvider.ProviderKey;

    // Production is an explicit operator release. In development/testing only an
    // isolated database AND provider account may process participant checkout jobs.
    public bool Allows(IHostEnvironment environment) => Enabled && (environment.IsProduction()
        ? ProductionApproved : IsolatedTestDatabaseConfirmed && IsolatedTestAccountConfirmed);
}
