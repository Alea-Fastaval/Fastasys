using System.Text.Json.Serialization;

namespace Fastasys.ApiService.Modules.Activities.Contracts;

/// <summary>the previous system aktiviteter.type: rolle, ottoviteter, braet, junior, system.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ActivityType>))]
public enum ActivityType
{
    Scenario,
    Quest,
    BoardGame,
    Junior,
    System
}
