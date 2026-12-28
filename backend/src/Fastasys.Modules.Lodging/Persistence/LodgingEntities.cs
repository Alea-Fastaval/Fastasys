namespace Fastasys.Modules.Lodging.Persistence;

// A row without a room explicitly suppresses assignment. No row means the night still needs a decision.
internal sealed class LodgingAssignment
{
    public int ParticipantId { get; set; }
    public DateOnly Date { get; set; }
    public int? RoomId { get; set; }
}

internal sealed class LodgingGroup
{
    public int Id { get; set; }
    public DateOnly EditionStart { get; set; }
}

internal sealed class LodgingGroupMember
{
    public int ParticipantId { get; set; }
    public DateOnly EditionStart { get; set; }
    public int GroupId { get; set; }
    public LodgingGroup Group { get; set; } = null!;
}

internal sealed class ParticipantReference { public int Id { get; set; } }
internal sealed class RoomReference { public int Id { get; set; } }
