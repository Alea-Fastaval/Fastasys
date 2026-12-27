namespace Fastasys.ApiService.Modules.Rooms.Contracts;

public sealed record LodgingRoomFact(int Id, string Name, string Location, int Capacity, string? RoomType, bool IsDefault);

public interface IRoomLodgingFacts
{
    Task<IReadOnlyList<LodgingRoomFact>> ReadPlanningRoomsAsync(int[] assignedRoomIds, CancellationToken ct);
    Task<IReadOnlyDictionary<int, int>> ReadCapacitiesAsync(int[] roomIds, CancellationToken ct);
}
