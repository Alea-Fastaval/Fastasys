namespace Fastasys.Modules.Rooms.Persistence;

internal sealed class RoomAttributeDefinition
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string NameKey { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string? OptionsJson { get; set; }
}

internal sealed class RoomAttributeValue
{
    public int RoomId { get; set; }
    public int DefinitionId { get; set; }
    public RoomAttributeDefinition Definition { get; set; } = null!;
    public bool? BooleanValue { get; set; }
    public int? IntegerValue { get; set; }
    public string? TextValue { get; set; }
}
