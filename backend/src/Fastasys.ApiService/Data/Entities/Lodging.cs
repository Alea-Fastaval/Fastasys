namespace Fastasys.ApiService.Data.Entities;

// A row without a room explicitly suppresses assignment. No row means the night still needs a decision.
public sealed class LodgingAssignment
{
    public int ParticipantId { get; set; }
    public DateOnly Date { get; set; }
    public int? RoomId { get; set; }
    public Participant Participant { get; set; } = null!;
}

public sealed class LodgingGroup
{
    public int Id { get; set; }
    public DateOnly EditionStart { get; set; }
}

public sealed class LodgingGroupMember
{
    public int ParticipantId { get; set; }
    public DateOnly EditionStart { get; set; }
    public int GroupId { get; set; }
    public LodgingGroup Group { get; set; } = null!;
}
