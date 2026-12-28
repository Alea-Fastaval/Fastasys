namespace Fastasys.Modules.HeroForce.Persistence;

internal class HeroForceCategory
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string ColorHex { get; set; } = string.Empty;

    // Explicit link to real signup categories. Old scaffold categories remain usable without guessing a match.
    public int? AvailabilityCategoryId { get; set; }
    public HeroTaskCategory? AvailabilityCategory { get; set; }

    public virtual ICollection<HeroForceShift> Shifts { get; set; } = new List<HeroForceShift>();
}

internal class HeroStaffingRequest
{
    public int Id { get; set; }
    public int OrganizerAreaId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string MeetingPlace { get; set; } = string.Empty;
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public int RequestedParticipants { get; set; }
    public int Revision { get; set; }
}

internal class HeroForceShift
{
    public int Id { get; set; }
    public int CategoryId { get; set; }
    public int? StaffingRequestId { get; set; }
    public HeroStaffingRequest? StaffingRequest { get; set; }
    public bool UsesTaskStart { get; set; }
    public string MeetingPlace { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public int MaxParticipants { get; set; }

    public virtual HeroForceCategory Category { get; set; } = null!;
    public virtual ICollection<HeroForceShiftParticipant> Participants { get; set; } = new List<HeroForceShiftParticipant>();
}

internal class HeroForceShiftParticipant
{
    public int Id { get; set; }
    public int ShiftId { get; set; }
    public int ParticipantId { get; set; }
    public DateTime SignedUpAt { get; set; }

    public virtual HeroForceShift Shift { get; set; } = null!;
}

internal sealed class HeroOrganizerAreaReference { public int Id { get; set; } }
