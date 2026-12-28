using Fastasys.ApiService.Contracts;
using Fastasys.ApiService.Modules.Participants.Contracts;
using System.ComponentModel.DataAnnotations.Schema;

namespace Fastasys.Modules.Participants.Persistence;

[Table("participants")]
internal sealed class Participant : ParticipantProfileData
{
    public Country Country { get; set; } = null!;
    public ParticipantCategory Category { get; set; } = null!;
    public ParticipantAreaReference? OrganizerArea { get; set; }
    public Participant? ReportsToOrganizer { get; set; }
    public ParticipantActivityReference? GameActivity { get; set; }
    public IdCardTemplate? IdCardTemplate { get; set; }
}

internal sealed class ParticipantAreaReference { public int Id { get; set; } }
internal sealed class ParticipantActivityReference { public int Id { get; set; } }
