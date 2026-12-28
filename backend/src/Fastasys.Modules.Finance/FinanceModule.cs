using Fastasys.ApiService.Modules.Finance.Budgets;
using Fastasys.ApiService.Modules.Finance.Contracts;
using Fastasys.ApiService.Modules.Finance.Receipts;
using Fastasys.ApiService.Modules.Finance.Reporting;
using Fastasys.Modules.Finance.Persistence;
using Fastasys.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.ApiService.Modules.Finance;

public static class FinanceModule
{
    public static IServiceCollection AddFinanceModule(this IServiceCollection services) =>
        services.AddModuleDbContext<FinanceDbContext>(FinanceDbContext.HistoryTable, "FinanceFallback")
            .AddScoped<IFinanceAreaBudgetFacts, FinanceAreaBudgetFacts>()
            .AddScoped<IFinanceBudgets, FinanceBudgets>()
            .AddScoped<IFinanceReceipts, FinanceReceipts>()
            .AddScoped<IFinanceReportingFacts, FinanceReportingFacts>();
}
