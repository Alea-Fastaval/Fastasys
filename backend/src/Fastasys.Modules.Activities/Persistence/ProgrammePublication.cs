using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fastasys.Modules.Activities.Persistence;

internal sealed class ProgrammePublication
{
    public int ActivityId { get; set; }
    public Activity Activity { get; set; } = null!;
    public int FestivalYear { get; set; }
    public DateTimeOffset ActivityUpdatedAt { get; set; }
    public DateTimeOffset PublishedAt { get; set; }
}

internal sealed class ProgrammePublicationConfiguration : IEntityTypeConfiguration<ProgrammePublication>
{
    public void Configure(EntityTypeBuilder<ProgrammePublication> builder)
    {
        builder.ToTable("programme_publications");
        builder.HasKey(row => new { row.ActivityId, row.FestivalYear });
        builder.HasOne(row => row.Activity).WithMany().HasForeignKey(row => row.ActivityId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(row => row.FestivalYear);
        builder.Property(row => row.PublishedAt).IsConcurrencyToken();
    }
}
