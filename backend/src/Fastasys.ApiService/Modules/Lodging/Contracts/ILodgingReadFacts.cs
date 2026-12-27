namespace Fastasys.ApiService.Modules.Lodging.Contracts;

public record LodgingSearchRoomDto(int Id, string Name);

public record LodgingSearchOptionsDto(IReadOnlyList<LodgingSearchRoomDto> Rooms, DateOnly[] Nights);
public sealed record LodgingSearchCriterion(int RoomId, DateOnly? Night = null);

public interface ILodgingReadFacts
{
    Task<LodgingConflict[]> ReadCapacityImpactAsync(int roomId, int proposedCapacity, CancellationToken ct);
    Task<Dictionary<LodgingSearchCriterion, HashSet<int>>> ReadMatchesAsync(LodgingSearchCriterion[] criteria, CancellationToken ct);
    Task<LodgingSearchOptionsDto> ReadOptionsAsync(CancellationToken ct);
    Task<LodgingNight[]> ReadAssignedRoomsAsync(int participantId, CancellationToken ct);
}
