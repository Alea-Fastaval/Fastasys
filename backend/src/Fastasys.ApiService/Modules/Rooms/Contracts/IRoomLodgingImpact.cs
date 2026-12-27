namespace Fastasys.ApiService.Modules.Rooms.Contracts;

public sealed record RoomCapacityConflict(int RoomId, DateOnly Date, int Capacity, int Assigned, int Over);

public interface IRoomLodgingImpact
{
    Task<RoomCapacityConflict[]> ReadAsync(int roomId, int proposedCapacity, CancellationToken ct);
}
