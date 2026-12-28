using Fastasys.ApiService.Data;
using AuditEntry = Fastasys.ApiService.Data.Entities.AuditEntry;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Rooms.Persistence;

internal sealed class RoomsDbContext(DbContextOptions<RoomsDbContext> options, IAuditRequest? auditRequest = null) : DbContext(options)
{
    internal const string HistoryTable = "__EFMigrationsHistory_Rooms";
    internal DbSet<Room> Rooms => Set<Room>();
    internal DbSet<RoomAttachment> RoomAttachments => Set<RoomAttachment>();
    internal DbSet<RoomAttributeDefinition> RoomAttributeDefinitions => Set<RoomAttributeDefinition>();
    internal DbSet<RoomAttributeValue> RoomAttributeValues => Set<RoomAttributeValue>();
    internal DbSet<VenueRoomMap> VenueRoomMaps => Set<VenueRoomMap>();
    internal DbSet<VenueRoomMapImage> VenueRoomMapImages => Set<VenueRoomMapImage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AuditEntry>().ToTable("audit_entries", table => table.ExcludeFromMigrations());
        modelBuilder.Entity<AuditEntry>().HasIndex(entry => new { entry.OccurredAtUtc, entry.Id });
        modelBuilder.Entity<Room>().ToTable("Rooms", table => table.HasCheckConstraint(
            "CK_Rooms_SleepingCapacity",
            """("AllowsSleeping" AND "SleepingCapacity" IS NOT NULL AND "SleepingCapacity" >= 0) OR (NOT "AllowsSleeping" AND "SleepingCapacity" IS NULL)"""));

        modelBuilder.Entity<Room>(room =>
        {
            room.Property(item => item.IsBookable).HasDefaultValue(true).HasSentinel(true);
            room.Property(item => item.LodgingRoomType).HasMaxLength(16);
            room.HasIndex(item => item.IsDefaultLodgingRoom).IsUnique().HasFilter(""" "IsDefaultLodgingRoom" """);
            room.ToTable("Rooms", table => table.HasCheckConstraint(
                "CK_Rooms_LodgingType",
                """
                ("LodgingRoomType" IS NULL OR "LodgingRoomType" IN ('regular', 'sober', 'youth', 'organizer', 'family'))
                AND (NOT "IsDefaultLodgingRoom" OR ("AllowsSleeping" AND "SleepingCapacity" > 0
                    AND "LodgingRoomType" IS NOT NULL AND "LodgingRoomType" = 'regular'))
                """));
        });

        modelBuilder.Entity<RoomAttachment>(attachment =>
        {
            attachment.ToTable("room_attachments");
            attachment.HasOne<Room>().WithMany().HasForeignKey(item => item.RoomId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RoomAttributeDefinition>(definition =>
        {
            definition.ToTable("RoomAttributeDefinitions", table => table.HasCheckConstraint(
                "CK_RoomAttributeDefinitions_Type", """ "Type" IN ('boolean', 'integer', 'text', 'longText', 'dropdown') """));
            definition.Property(d => d.Name).HasMaxLength(100);
            definition.Property(d => d.NameKey).HasMaxLength(160);
            definition.Property(d => d.Type).HasMaxLength(12);
            definition.Property(d => d.OptionsJson).HasColumnType("jsonb");
            definition.HasIndex(d => d.NameKey).IsUnique();
        });

        modelBuilder.Entity<RoomAttributeValue>(value =>
        {
            value.ToTable("RoomAttributeValues", table => table.HasCheckConstraint(
                "CK_RoomAttributeValues_OneValue",
                """num_nonnulls("BooleanValue", "IntegerValue", "TextValue") = 1 AND ("IntegerValue" IS NULL OR "IntegerValue" >= 0)"""));
            value.HasKey(v => new { v.RoomId, v.DefinitionId });
            value.Property(v => v.TextValue).HasMaxLength(4000);
            value.HasOne<Room>().WithMany(room => room.Attributes).HasForeignKey(v => v.RoomId).OnDelete(DeleteBehavior.Cascade);
            value.HasOne(v => v.Definition).WithMany().HasForeignKey(v => v.DefinitionId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder
            .Entity<VenueRoomMapImage>()
            .HasOne<VenueRoomMap>()
            .WithOne()
            .HasForeignKey<VenueRoomMapImage>(image => image.MapId)
            .OnDelete(DeleteBehavior.Cascade);

    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        if (auditRequest?.Actor is not int actor || RoomAudit.Capture(ChangeTracker) is not { Length: > 0 } changes)
            return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        return AuditedSave.ExecuteAsync(this, base.SaveChangesAsync, acceptAllChangesOnSuccess, actor, changes, cancellationToken);
    }
}
