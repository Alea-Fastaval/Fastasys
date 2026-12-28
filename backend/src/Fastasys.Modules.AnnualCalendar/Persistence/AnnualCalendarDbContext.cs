using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.AnnualCalendar.Persistence;

internal sealed class AnnualCalendarDbContext(DbContextOptions<AnnualCalendarDbContext> options) : DbContext(options)
{
    internal DbSet<AnnualCalendarEntry> AnnualCalendarEntries => Set<AnnualCalendarEntry>();

    // The historical API migrations still create the existing table; new migrations belong here.
    internal static void ConfigurePostgres(DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory_AnnualCalendar"));

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<AnnualCalendarEntry>();
}
