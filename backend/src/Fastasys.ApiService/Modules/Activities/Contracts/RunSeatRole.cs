using System.Text.Json.Serialization;

namespace Fastasys.ApiService.Modules.Activities.Contracts;

/// <summary>the previous system pladser.type: spiller, spilleder.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<RunSeatRole>))]
public enum RunSeatRole
{
    Player,
    GameMaster
}
