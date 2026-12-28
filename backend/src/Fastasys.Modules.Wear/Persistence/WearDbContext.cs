using Fastasys.ApiService.Modules.Wear.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Wear.Persistence;

internal sealed class WearDbContext(DbContextOptions<WearDbContext> options) : DbContext(options)
{
    internal const string HistoryTable = "__EFMigrationsHistory_Wear";
    internal DbSet<WearType> WearTypes => Set<WearType>();
    internal DbSet<WearPrice> WearPrices => Set<WearPrice>();
    internal DbSet<WearAttribute> WearAttributes => Set<WearAttribute>();
    internal DbSet<WearVariantAttribute> WearVariantAttributes => Set<WearVariantAttribute>();
    internal DbSet<ParticipantWearOrder> ParticipantWearOrders => Set<ParticipantWearOrder>();
    internal DbSet<ParticipantWearOrderAttribute> ParticipantWearOrderAttributes => Set<ParticipantWearOrderAttribute>();
    internal DbSet<WearImage> WearImages => Set<WearImage>();
    internal DbSet<WearImageLink> WearImageLinks => Set<WearImageLink>();
    internal DbSet<WearCategoryReference> ParticipantCategories => Set<WearCategoryReference>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<WearCategoryReference>().ToTable("participant_categories", table => table.ExcludeFromMigrations());
        modelBuilder.Entity<WearParticipantReference>().ToTable("participants", table => table.ExcludeFromMigrations());
        // The previous system wearpriser: unique (wear_id, brugerkategori_id), foreign keys without ON DELETE CASCADE; the previous system deleted
        // a wear type's prices before the type. A price that participants have ordered can't be deleted.
        modelBuilder.Entity<WearPrice>(price =>
        {
            price.HasOne(p => p.WearType)
                .WithMany(w => w.Prices)
                .HasForeignKey(p => p.WearTypeId)
                .OnDelete(DeleteBehavior.Cascade);
            price.HasOne(p => p.ParticipantCategory)
                .WithMany()
                .HasForeignKey(p => p.ParticipantCategoryId)
                .OnDelete(DeleteBehavior.Restrict);
            price.HasIndex(p => new { p.WearTypeId, p.ParticipantCategoryId }).IsUnique();
        });

        // The 19 the previous system sizes are seeded with ids 1-19, so new attributes start after them
        modelBuilder.Entity<WearAttribute>(attribute =>
        {
            attribute.Property(a => a.Kind).HasConversion<string>();
            attribute.Property(a => a.Id).HasIdentityOptions(startValue: WearAttribute.FirstNewId);
            if (!Database.IsRelational())
                attribute.HasData(WearSizeSeed.Sizes.Select(row => new WearAttribute
                {
                    Id = row.Id,
                    Kind = WearAttributeKind.Size,
                    NameDanish = row.Danish,
                    NameEnglish = row.English,
                    Position = row.Id,
                }));
        });

        // The previous system wear_attribute_available: primary key (wear_id, attribute_id, variant), both foreign keys ON DELETE
        // CASCADE. The previous system has no way to delete an attribute, so the attribute side is RESTRICT here.
        modelBuilder.Entity<WearVariantAttribute>(variant =>
        {
            variant.HasKey(v => new { v.WearTypeId, v.Variant, v.AttributeId });
            variant.HasOne(v => v.WearType)
                .WithMany(w => w.VariantAttributes)
                .HasForeignKey(v => v.WearTypeId)
                .OnDelete(DeleteBehavior.Cascade);
            variant.HasOne(v => v.Attribute)
                .WithMany()
                .HasForeignKey(v => v.AttributeId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // The previous system deltagere_wear_order: foreign keys without ON DELETE CASCADE. Deleting a participant removes their
        // orders (the previous system's code does that, Deltagere::removeAllWear); an ordered price can't be deleted.
        modelBuilder.Entity<ParticipantWearOrder>(order =>
        {
            order.HasOne(o => o.Participant)
                .WithMany()
                .HasForeignKey(o => o.ParticipantId)
                .OnDelete(DeleteBehavior.Cascade);
            order.HasOne(o => o.WearPrice)
                .WithMany()
                .HasForeignKey(o => o.WearPriceId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // The previous system deltagere_wear_order_attributes: primary key (order_id, attribute_id), cascades with the order
        modelBuilder.Entity<ParticipantWearOrderAttribute>(attribute =>
        {
            attribute.HasKey(a => new { a.OrderId, a.AttributeId });
            attribute.HasOne(a => a.Order)
                .WithMany(o => o.Attributes)
                .HasForeignKey(a => a.OrderId)
                .OnDelete(DeleteBehavior.Cascade);
            attribute.HasOne(a => a.Attribute)
                .WithMany()
                .HasForeignKey(a => a.AttributeId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // The previous system refused to upload a second file with the same name
        modelBuilder.Entity<WearImage>().HasIndex(i => i.FileName).IsUnique();

        // The previous system wear_image_connection: primary key (image_id, wear_id, attribute_id), cascades with the image and the
        // wear type. "Alle" was a special attribute row; here it is a missing attribute, unique like any other.
        modelBuilder.Entity<WearImageLink>(link =>
        {
            link.HasOne(l => l.WearImage)
                .WithMany()
                .HasForeignKey(l => l.WearImageId)
                .OnDelete(DeleteBehavior.Cascade);
            link.HasOne(l => l.WearType)
                .WithMany(w => w.ImageLinks)
                .HasForeignKey(l => l.WearTypeId)
                .OnDelete(DeleteBehavior.Cascade);
            link.HasOne(l => l.Attribute)
                .WithMany()
                .HasForeignKey(l => l.AttributeId)
                .OnDelete(DeleteBehavior.Restrict);
            link.HasIndex(l => new { l.WearImageId, l.WearTypeId, l.AttributeId }).IsUnique().AreNullsDistinct(false);
        });
    }
}
