using Fastasys.Modules.AnnualCalendar.Contracts;
using Fastasys.Modules.AnnualCalendar.Entries;
using Fastasys.Modules.AnnualCalendar.Persistence;
using Fastasys.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Modules.AnnualCalendar;

public static class AnnualCalendarModule
{
    public static IServiceCollection AddAnnualCalendarModule(this IServiceCollection services) =>
        services.AddModuleDbContext<AnnualCalendarDbContext>(AnnualCalendarDbContext.HistoryTable, "AnnualCalendarFallback").AddScoped<IAnnualCalendarEntries, CalendarEntries>();
}
