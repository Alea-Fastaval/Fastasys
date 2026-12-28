namespace Fastasys.ApiService.Modules.Rooms.Attributes;

public record RoomAttributeOptionDto(Guid Id, string Label);
public record RoomAttributeDefinitionDto(int Id, string Name, string Type, IReadOnlyList<RoomAttributeOptionDto> Options);
public record SaveRoomAttributeDefinitionDto(string? Name, string? Type, IReadOnlyList<RoomAttributeOptionDto?>? Options = null);
