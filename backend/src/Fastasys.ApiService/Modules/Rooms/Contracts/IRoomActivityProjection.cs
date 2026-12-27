namespace Fastasys.ApiService.Modules.Rooms.Contracts;

public sealed record RoomActivityDto(int Id, int ActivityId, string ActivityName, DateTime Start, DateTime End, int? TeamNumber);

// Cross-owner read projection. The application composition adapter reads existing
// activity reservations; this interface does not expose activity entities or writes.
public interface IRoomActivityProjection
{
    Task<IReadOnlyList<RoomActivityDto>> ReadAsync(int roomId, CancellationToken ct);
    Task<bool> IsReferencedAsync(int roomId, CancellationToken ct);
}
