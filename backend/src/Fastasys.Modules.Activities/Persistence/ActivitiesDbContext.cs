using Fastasys.ApiService.Data;
using AuditEntry = Fastasys.ApiService.Data.Entities.AuditEntry;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Activities.Persistence;

internal sealed class ActivitiesDbContext(DbContextOptions<ActivitiesDbContext> options, IAuditRequest? auditRequest = null) : DbContext(options)
{
    internal const string HistoryTable = "__EFMigrationsHistory_Activities";
    internal DbSet<ActivityArtwork> ActivityArtworks => Set<ActivityArtwork>();
    internal DbSet<ActivitySettings> ActivitySettings => Set<ActivitySettings>();
    internal DbSet<ActivityReference> Activities => Set<ActivityReference>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AuditEntry>().ToTable("audit_entries", table => table.ExcludeFromMigrations());
        modelBuilder.Entity<AuditEntry>().HasIndex(entry => new { entry.OccurredAtUtc, entry.Id });
        modelBuilder.Entity<ActivityReference>().ToTable("activities", table => table.ExcludeFromMigrations());
        modelBuilder.Entity<ActivityReference>().Property(row => row.Type).HasConversion<string>();
        modelBuilder.ApplyConfiguration(new ActivityArtworkConfiguration());
        modelBuilder.Entity<ActivitySettings>(settings =>
        {
            settings.Property(row => row.Id).ValueGeneratedNever();
            if (!Database.IsRelational()) settings.HasData(new ActivitySettings());
        });
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        if (auditRequest?.Actor is not int actor) return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        var changes = ChangeTracker.Entries<ActivityArtwork>()
            .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Select(entry =>
            {
                var action = entry.State == EntityState.Added ? "create" : entry.State == EntityState.Modified ? "update" : "delete";
                return new AuditChange("activityArtwork", entry, action, action == "create" ? "" : AuditChange.Key(entry), null);
            }).ToArray();
        return changes.Length == 0 ? base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken)
            : AuditedSave.ExecuteAsync(this, base.SaveChangesAsync, acceptAllChangesOnSuccess, actor, changes, cancellationToken);
    }
}
