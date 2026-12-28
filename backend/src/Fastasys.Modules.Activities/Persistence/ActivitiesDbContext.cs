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
    internal DbSet<Activity> Activities => Set<Activity>();
    internal DbSet<Schedule> Schedules => Set<Schedule>();
    internal DbSet<ScheduleBlock> ScheduleBlocks => Set<ScheduleBlock>();
    internal DbSet<ScheduleSignup> ScheduleSignups => Set<ScheduleSignup>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AuditEntry>().ToTable("audit_entries", table => table.ExcludeFromMigrations());
        modelBuilder.Entity<AuditEntry>().HasIndex(entry => new { entry.OccurredAtUtc, entry.Id });
        modelBuilder.Entity<ActivityRoomReference>().ToTable("Rooms", table => table.ExcludeFromMigrations());
        modelBuilder.Entity<Activity>(activity =>
        {
            activity.Property(a => a.Type).HasConversion<string>();
            activity.Property(a => a.PlayerLanguage).HasConversion<string>();
            activity.Property(a => a.GameMasterLanguage).HasConversion<string>();
            activity.Property(a => a.AutoSignupCategory).HasConversion<string>();
        });

        // The previous system refuses to delete an activity that still has runs (afviklinger FK without cascade)
        modelBuilder
            .Entity<Schedule>()
            .HasOne(s => s.Activity)
            .WithMany(a => a.Schedules)
            .HasForeignKey(s => s.ActivityId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<ScheduleBlock>(block =>
        {
            block.HasOne(b => b.Schedule).WithMany(s => s.AdditionalBlocks).HasForeignKey(b => b.ScheduleId);
            block.HasOne(b => b.Room).WithMany().HasForeignKey(b => b.RoomId).OnDelete(DeleteBehavior.Restrict);
            block.HasIndex(b => new { b.ScheduleId, b.StartTime }).IsUnique();
            block.ToTable(table => table.HasCheckConstraint("CK_schedule_blocks_time_order", "\"EndTime\" > \"StartTime\""));
        });

        modelBuilder.Entity<Schedule>()
            .HasOne(schedule => schedule.BriefingRoom)
            .WithMany()
            .HasForeignKey(schedule => schedule.BriefingRoomId)
            .OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<ActivityParticipantReference>().ToTable("participants", table => table.ExcludeFromMigrations());
        modelBuilder.Entity<ScheduleSignup>(signup =>
        {
            signup.HasKey(s => new { s.ParticipantId, s.ScheduleId, s.Role });
            signup.HasOne(s => s.Participant).WithMany().HasForeignKey(s => s.ParticipantId).OnDelete(DeleteBehavior.Cascade);
            signup.HasOne(s => s.Schedule).WithMany(s => s.Signups).HasForeignKey(s => s.ScheduleId).OnDelete(DeleteBehavior.Restrict);
            signup.Property(s => s.Role).HasConversion<string>();
        });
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
        var changes = ActivityAudit.Capture(ChangeTracker);
        return changes.Length == 0 ? base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken)
            : AuditedSave.ExecuteAsync(this, base.SaveChangesAsync, acceptAllChangesOnSuccess, actor, changes, cancellationToken);
    }
}
