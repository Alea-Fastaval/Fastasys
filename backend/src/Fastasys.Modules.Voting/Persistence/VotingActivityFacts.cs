namespace Fastasys.Modules.Voting.Persistence;

// Read-only projections of Activities-owned tables. The persisted ActivityType is a text key.
internal sealed class VotingActivity
{
    public int Id { get; set; }
    public string Type { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string TitleEnglish { get; set; } = string.Empty;
}

internal sealed class VotingSchedule
{
    public int Id { get; set; }
    public int ActivityId { get; set; }
    public VotingActivity Activity { get; set; } = null!;
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public ICollection<VotingScheduleBlock> AdditionalBlocks { get; set; } = new List<VotingScheduleBlock>();
}

internal sealed class VotingScheduleBlock
{
    public int Id { get; set; }
    public int ScheduleId { get; set; }
    public VotingSchedule Schedule { get; set; } = null!;
    public DateTime EndTime { get; set; }
}
