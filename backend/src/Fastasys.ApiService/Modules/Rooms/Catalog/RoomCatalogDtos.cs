using System.Text.Json;

namespace Fastasys.ApiService.Modules.Rooms.Catalog;

public record RoomDto(int Id, string Name, string Location, int Capacity, string Description)
{
    public IReadOnlyList<RoomAttributeAssignmentDto> Attributes { get; init; } = [];
    public bool IsBookable { get; init; } = true;
    public int PhotoCount { get; init; }
    public bool AllowsSleeping { get; init; }
    public int? SleepingCapacity { get; init; }
    public string? LodgingRoomType { get; init; }
    public bool IsDefaultLodgingRoom { get; init; }
}

public record RoomFieldsDto(string? Name, string? Location, int? Capacity, string? Description,
    IReadOnlyList<RoomAttributeAssignmentDto?>? Attributes = null, bool? AllowsSleeping = null, int? SleepingCapacity = null,
    bool? IsBookable = null, string? LodgingRoomType = null, bool? IsDefaultLodgingRoom = null, string? LodgingImpactToken = null);

public record RoomAttributeAssignmentDto(int DefinitionId, JsonElement Value);
