using Fastasys.ApiService.Modules.Activities.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fastasys.Modules.Activities.Persistence;

/// <summary>A single Junior wish for one game on one convention day, independently of its real occurrences.</summary>
internal sealed class JuniorSignupGroup
{
    public int Id { get; set; }
    public int ActivityId { get; set; }
    public Activity Activity { get; set; } = null!;
    public DateOnly ConventionDay { get; set; }
    public int MaxPlayerWishes { get; set; }
    public ICollection<JuniorSignupGroupMember> Members { get; set; } = [];
    public ICollection<JuniorSignupGroupWish> Wishes { get; set; } = [];
}

/// <summary>One actual occurrence may belong to at most one alternative choice.</summary>
internal sealed class JuniorSignupGroupMember
{
    public int ScheduleId { get; set; }
    public Schedule Schedule { get; set; } = null!;
    public int GroupId { get; set; }
    public JuniorSignupGroup Group { get; set; } = null!;
}

/// <summary>A preference, not an allocated team seat or time interval.</summary>
internal sealed class JuniorSignupGroupWish
{
    public int ParticipantId { get; set; }
    public ActivityParticipantReference Participant { get; set; } = null!;
    public int GroupId { get; set; }
    public JuniorSignupGroup Group { get; set; } = null!;
    public RunSeatRole Role { get; set; }
    public int Priority { get; set; }
}

internal sealed class JuniorSignupGroupConfiguration : IEntityTypeConfiguration<JuniorSignupGroup>,
    IEntityTypeConfiguration<JuniorSignupGroupMember>, IEntityTypeConfiguration<JuniorSignupGroupWish>
{
    public void Configure(EntityTypeBuilder<JuniorSignupGroup> builder)
    {
        builder.ToTable("junior_signup_groups", table =>
            table.HasCheckConstraint("CK_junior_signup_groups_max_player_wishes", "\"MaxPlayerWishes\" >= 0"));
        builder.HasIndex(row => new { row.ActivityId, row.ConventionDay }).IsUnique();
        builder.HasOne(row => row.Activity).WithMany().HasForeignKey(row => row.ActivityId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<JuniorSignupGroupMember> builder)
    {
        builder.ToTable("junior_signup_group_members");
        builder.HasKey(row => row.ScheduleId);
        builder.Property(row => row.ScheduleId).ValueGeneratedNever();
        builder.HasOne(row => row.Schedule).WithMany().HasForeignKey(row => row.ScheduleId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(row => row.Group).WithMany(group => group.Members).HasForeignKey(row => row.GroupId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<JuniorSignupGroupWish> builder)
    {
        builder.ToTable("junior_signup_group_wishes");
        builder.HasKey(row => new { row.ParticipantId, row.GroupId, row.Role });
        builder.Property(row => row.Role).HasConversion<string>();
        builder.HasOne(row => row.Participant).WithMany().HasForeignKey(row => row.ParticipantId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(row => row.Group).WithMany(group => group.Wishes).HasForeignKey(row => row.GroupId).OnDelete(DeleteBehavior.Restrict);
    }
}
