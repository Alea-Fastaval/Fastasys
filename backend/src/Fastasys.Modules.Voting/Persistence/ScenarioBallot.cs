using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace Fastasys.Modules.Voting.Persistence;

[Table("scenario_ballots")]
internal sealed class ScenarioBallot
{
    [MaxLength(64)]
    [JsonIgnore]
    public string CodeHash { get; set; } = string.Empty;

    public int ScheduleId { get; set; }
    public VotingSchedule Schedule { get; set; } = null!;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? CastAt { get; set; }
    public bool? Choice { get; set; }
}
