using Microsoft.EntityFrameworkCore;
using Fastasys.Persistence;

namespace Fastasys.Modules.AnnualCalendar.Persistence;

internal sealed class AnnualCalendarDbContext(DbContextOptions<AnnualCalendarDbContext> options) : DbContext(options)
{
    internal DbSet<AnnualCalendarEntry> AnnualCalendarEntries => Set<AnnualCalendarEntry>();

    // The historical API migrations still create the existing table; new migrations belong here.
    internal const string HistoryTable = "__EFMigrationsHistory_AnnualCalendar";

    internal static void ConfigurePostgres(DbContextOptionsBuilder options, string connectionString) =>
        ModuleDbContexts.ConfigurePostgres(options, connectionString, HistoryTable);

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<AnnualCalendarEntry>();
}
