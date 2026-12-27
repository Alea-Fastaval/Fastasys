using Fastasys.ApiService.Modules.Finance.Budgets;
using Fastasys.ApiService.Modules.Finance.Contracts;
using Fastasys.ApiService.Modules.Finance.Reporting;
using Fastasys.ApiService.ReadProjections.Finance;

namespace Fastasys.ApiService.Modules.Finance;

internal static class FinanceModule
{
    public static IServiceCollection AddFinanceModule(this IServiceCollection services) =>
        services.AddScoped<IFinanceAreaBudgetFacts, FinanceAreaBudgetFacts>()
            .AddScoped<IOutletAccountingFacts, OutletAccountingFacts>();
}
