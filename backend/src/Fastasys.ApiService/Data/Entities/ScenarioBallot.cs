using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace Fastasys.ApiService.Data.Entities;

[Table("scenario_ballots")]
public sealed class ScenarioBallot
{
    [MaxLength(64)]
    [JsonIgnore]
    public string CodeHash { get; set; } = string.Empty;

    public int ScheduleId { get; set; }
    public Schedule Schedule { get; set; } = null!;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? CastAt { get; set; }
    public bool? Choice { get; set; }
}
