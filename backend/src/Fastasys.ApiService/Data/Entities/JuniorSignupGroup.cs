using Fastasys.ApiService.Modules.Activities.Contracts;

namespace Fastasys.ApiService.Data.Entities;

// Transitional read projection. The Activities module owns every write and migration.
public sealed class JuniorSignupGroup
{
    public int Id { get; set; }
    public int ActivityId { get; set; }
    public Activity Activity { get; set; } = null!;
    public DateOnly ConventionDay { get; set; }
    public int MaxPlayerWishes { get; set; }
    public ICollection<JuniorSignupGroupMember> Members { get; set; } = [];
    public ICollection<JuniorSignupGroupWish> Wishes { get; set; } = [];
}

public sealed class JuniorSignupGroupMember
{
    public int ScheduleId { get; set; }
    public Schedule Schedule { get; set; } = null!;
    public int GroupId { get; set; }
    public JuniorSignupGroup Group { get; set; } = null!;
}

public sealed class JuniorSignupGroupWish
{
    public int ParticipantId { get; set; }
    public Participant Participant { get; set; } = null!;
    public int GroupId { get; set; }
    public JuniorSignupGroup Group { get; set; } = null!;
    public RunSeatRole Role { get; set; }
    public int Priority { get; set; }
}
