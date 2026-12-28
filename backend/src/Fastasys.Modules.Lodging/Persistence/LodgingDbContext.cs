using Fastasys.ApiService.Data;
using AuditEntry = Fastasys.ApiService.Data.Entities.AuditEntry;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Lodging.Persistence;

internal sealed class LodgingDbContext(DbContextOptions<LodgingDbContext> options, IAuditRequest? auditRequest = null) : DbContext(options)
{
    internal const string HistoryTable = "__EFMigrationsHistory_Lodging";
    internal DbSet<LodgingAssignment> LodgingAssignments => Set<LodgingAssignment>();
    internal DbSet<LodgingGroup> LodgingGroups => Set<LodgingGroup>();
    internal DbSet<LodgingGroupMember> LodgingGroupMembers => Set<LodgingGroupMember>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AuditEntry>().ToTable("audit_entries", table => table.ExcludeFromMigrations());
        modelBuilder.Entity<AuditEntry>().HasIndex(entry => new { entry.OccurredAtUtc, entry.Id });
        modelBuilder.Entity<ParticipantReference>().ToTable("participants", table => table.ExcludeFromMigrations());
        modelBuilder.Entity<RoomReference>().ToTable("Rooms", table => table.ExcludeFromMigrations());
        modelBuilder.Entity<LodgingAssignment>(assignment =>
        {
            assignment.ToTable("lodging_assignments");
            assignment.HasKey(item => new { item.ParticipantId, item.Date });
            assignment.HasIndex(item => new { item.RoomId, item.Date });
            assignment.HasOne<ParticipantReference>().WithMany().HasForeignKey(item => item.ParticipantId)
                .OnDelete(DeleteBehavior.Cascade);
            assignment.HasOne<RoomReference>().WithMany().HasForeignKey(item => item.RoomId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<LodgingGroup>().ToTable("lodging_groups");
        modelBuilder.Entity<LodgingGroupMember>(member =>
        {
            member.ToTable("lodging_group_members");
            member.HasKey(item => new { item.EditionStart, item.ParticipantId });
            member.HasOne<ParticipantReference>().WithMany().HasForeignKey(item => item.ParticipantId)
                .OnDelete(DeleteBehavior.Cascade);
            member.HasOne(item => item.Group).WithMany().HasForeignKey(item => item.GroupId)
                .OnDelete(DeleteBehavior.Cascade);
        });

    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        if (auditRequest?.Actor is not int actor) return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        var changes = ChangeTracker.Entries<LodgingAssignment>()
            .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Select(entry =>
            {
                var action = entry.State == EntityState.Added ? "create" : entry.State == EntityState.Modified ? "update" : "delete";
                return new AuditChange("lodgingAssignment", entry, action, action == "create" ? "" : AuditChange.Key(entry),
                    AuditChange.ModifiedFields(entry, [(nameof(LodgingAssignment.RoomId), "room")]));
            }).ToArray();
        return changes.Length == 0 ? base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken)
            : AuditedSave.ExecuteAsync(this, base.SaveChangesAsync, acceptAllChangesOnSuccess, actor, changes, cancellationToken);
    }
}
