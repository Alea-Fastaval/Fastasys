using Fastasys.Modules.AnnualCalendar.Contracts;
using Fastasys.Modules.AnnualCalendar.Entries;
using Fastasys.Modules.AnnualCalendar.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Modules.AnnualCalendar;

public static class AnnualCalendarModule
{
    public static IServiceCollection AddAnnualCalendarModule(this IServiceCollection services) =>
        services.AddModuleDbContext<AnnualCalendarDbContext>(AnnualCalendarDbContext.HistoryTable, "AnnualCalendarFallback").AddScoped<IAnnualCalendarEntries, CalendarEntries>();

    // Called after the legacy migration stream; the baseline adopts its existing table.
    public static Task MigrateAnnualCalendarAsync(this IServiceProvider services, CancellationToken ct = default) =>
        services.GetRequiredService<AnnualCalendarDbContext>().Database.MigrateAsync(ct);
}
