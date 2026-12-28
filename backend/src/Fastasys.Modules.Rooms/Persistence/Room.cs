namespace Fastasys.Modules.Rooms.Persistence;

internal class Room
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;
    public int Capacity { get; set; }
    public bool IsBookable { get; set; } = true;
    public bool AllowsSleeping { get; set; }
    public int? SleepingCapacity { get; set; }
    public string? LodgingRoomType { get; set; }
    public bool IsDefaultLodgingRoom { get; set; }
    public string Description { get; set; } = string.Empty;

    public ICollection<RoomAttributeValue> Attributes { get; set; } = new List<RoomAttributeValue>();
}
