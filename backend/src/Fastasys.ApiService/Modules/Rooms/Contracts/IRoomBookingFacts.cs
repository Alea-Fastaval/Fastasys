namespace Fastasys.ApiService.Modules.Rooms.Contracts;

public sealed record BookableRoom(int Id, string Name, string Location);

public interface IRoomBookingFacts
{
    Task<bool?> ReadBookabilityAsync(int id, CancellationToken ct = default);
    Task<IReadOnlyList<BookableRoom>> ReadBookableRoomsAsync(CancellationToken ct = default);
}
