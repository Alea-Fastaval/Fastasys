using Fastasys.Modules.AnnualCalendar.Contracts;
using Fastasys.Modules.AnnualCalendar.Entries;
using Fastasys.Modules.AnnualCalendar.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Fastasys.Modules.AnnualCalendar;

public static class AnnualCalendarModule
{
    public static IServiceCollection AddAnnualCalendarModule(this IServiceCollection services) =>
        services.AddDbContext<AnnualCalendarDbContext>((provider, options) =>
        {
            if (provider.GetRequiredService<IHostEnvironment>().IsEnvironment("Testing"))
            {
                options.UseInMemoryDatabase("AnnualCalendarFallback");
                return;
            }
            var connectionString = provider.GetRequiredService<IConfiguration>().GetConnectionString("DefaultConnection");
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new InvalidOperationException("ConnectionStrings:DefaultConnection must be configured outside Testing.");
            AnnualCalendarDbContext.ConfigurePostgres(options, connectionString);
        }).AddScoped<IAnnualCalendarEntries, CalendarEntries>();

    // Called after the legacy migration stream; the baseline adopts its existing table.
    public static Task MigrateAnnualCalendarAsync(this IServiceProvider services, CancellationToken ct = default) =>
        services.GetRequiredService<AnnualCalendarDbContext>().Database.MigrateAsync(ct);
}
