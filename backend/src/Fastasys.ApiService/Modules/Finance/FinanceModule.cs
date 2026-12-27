using Fastasys.ApiService.Modules.Finance.Budgets;
using Fastasys.ApiService.Modules.Finance.Contracts;

namespace Fastasys.ApiService.Modules.Finance;

internal static class FinanceModule
{
    public static IServiceCollection AddFinanceModule(this IServiceCollection services) =>
        services.AddScoped<IFinanceAreaBudgetFacts, FinanceAreaBudgetFacts>();
}
