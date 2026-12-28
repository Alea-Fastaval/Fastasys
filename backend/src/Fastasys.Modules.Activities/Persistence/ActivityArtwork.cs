using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fastasys.Modules.Activities.Persistence;

internal sealed class ActivityArtwork
{
    public int ActivityId { get; set; }
    public ActivityReference Activity { get; set; } = null!;
    public string AltText { get; set; } = "";
    public bool IsPublic { get; set; }
    public Guid Version { get; set; }
    public string ContentType { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public byte[] Bytes { get; set; } = [];
}

internal sealed class ActivityArtworkConfiguration : IEntityTypeConfiguration<ActivityArtwork>
{
    public void Configure(EntityTypeBuilder<ActivityArtwork> builder)
    {
        builder.ToTable("activity_artwork");
        builder.HasKey(artwork => artwork.ActivityId);
        builder.Property(artwork => artwork.ActivityId).ValueGeneratedNever();
        builder.HasOne(artwork => artwork.Activity).WithOne()
            .HasForeignKey<ActivityArtwork>(artwork => artwork.ActivityId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Property(artwork => artwork.AltText).HasMaxLength(250);
        builder.Property(artwork => artwork.ContentType).HasMaxLength(32);
        builder.Property(artwork => artwork.Version).IsConcurrencyToken();
    }
}
