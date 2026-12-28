using Fastasys.ApiService.Modules.Activities.Contracts;
using System.ComponentModel.DataAnnotations.Schema;

namespace Fastasys.Modules.Activities.Persistence;

[Table("schedule_signups")]
internal sealed class ScheduleSignup
{
    public int ParticipantId { get; set; }
    public ActivityParticipantReference Participant { get; set; } = null!;
    public int ScheduleId { get; set; }
    public Schedule Schedule { get; set; } = null!;
    public RunSeatRole Role { get; set; }
    public int Priority { get; set; }
}

internal sealed class ActivityParticipantReference
{
    public int Id { get; set; }
    public bool IsAnnulled { get; set; }
}
