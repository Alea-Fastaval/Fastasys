using Fastasys.ApiService.Modules.Lodging.Contracts;
using Fastasys.ApiService.Modules.Rooms.Contracts;

namespace Fastasys.ApiService.ReadProjections.Rooms;

// Composes the room input port with the lodging-owned capacity facts. Both providers use
// the caller's scoped DbContext and existing advisory transaction, without a module reference cycle.
internal sealed class RoomLodgingImpact(ILodgingReadFacts lodging) : IRoomLodgingImpact
{
    public async Task<RoomCapacityConflict[]> ReadAsync(int roomId, int proposedCapacity, CancellationToken ct) =>
        (await lodging.ReadCapacityImpactAsync(roomId, proposedCapacity, ct))
            .Select(row => new RoomCapacityConflict(row.RoomId, row.Date, row.Capacity, row.Assigned, row.Over)).ToArray();
}
