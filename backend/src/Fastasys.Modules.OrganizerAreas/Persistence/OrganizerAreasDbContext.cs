using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.OrganizerAreas.Persistence;

internal sealed class OrganizerAreasDbContext(DbContextOptions<OrganizerAreasDbContext> options) : DbContext(options)
{
    internal const string HistoryTable = "__EFMigrationsHistory_OrganizerAreas";
    internal DbSet<OrganizerArea> OrganizerAreas => Set<OrganizerArea>();
    internal DbSet<OrganizerAreaYear> OrganizerAreaYears => Set<OrganizerAreaYear>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AreaUser>().ToTable("users", table => table.ExcludeFromMigrations());
        if (!Database.IsRelational())
            modelBuilder.Entity<OrganizerArea>().HasData(OrganizerAreaSeed.Rows.Select(row => new OrganizerArea
            { Id = row.Id, NameDanish = row.NameDanish }));
        modelBuilder.Entity<OrganizerAreaYear>(year =>
        {
            year.HasKey(row => new { row.AreaId, row.Year });
            year.HasOne(row => row.Area).WithMany().HasForeignKey(row => row.AreaId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<OrganizerAreaAssignment>(assignment =>
        {
            assignment.Property(row => row.Name).HasMaxLength(150);
            assignment.HasOne<AreaUser>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.SetNull);
            assignment.HasOne<OrganizerAreaYear>().WithMany(row => row.Contacts)
                .HasForeignKey(row => new { row.AreaId, row.Year }).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
