using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fastasys.Modules.Activities.Persistence;

internal sealed class ScheduleVisibility
{
    public int ScheduleId { get; set; }
    public Schedule Schedule { get; set; } = null!;
    public bool ShowInSignup { get; set; } = true;
    public bool ShowInProgramme { get; set; } = true;
    public bool SignupOnly { get; set; }
}

internal sealed class ScheduleVisibilityConfiguration : IEntityTypeConfiguration<ScheduleVisibility>
{
    public void Configure(EntityTypeBuilder<ScheduleVisibility> builder)
    {
        builder.ToTable("schedule_visibility", table => table.HasCheckConstraint("CK_schedule_visibility_signup_only",
            "NOT \"SignupOnly\" OR (\"ShowInSignup\" AND NOT \"ShowInProgramme\")"));
        builder.HasKey(row => row.ScheduleId);
        builder.Property(row => row.ScheduleId).ValueGeneratedNever();
        builder.HasOne(row => row.Schedule).WithOne(s => s.Visibility)
            .HasForeignKey<ScheduleVisibility>(row => row.ScheduleId).OnDelete(DeleteBehavior.Cascade);
    }
}
