using System.Text.Json.Serialization;

namespace Fastasys.ApiService.Modules.Activities.Contracts;

/// <summary>Activity categories. Quest is the stable API and storage value for FastaQuest.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ActivityType>))]
public enum ActivityType
{
    Scenario,
    Quest,
    BoardGame,
    Junior,
    System
}
