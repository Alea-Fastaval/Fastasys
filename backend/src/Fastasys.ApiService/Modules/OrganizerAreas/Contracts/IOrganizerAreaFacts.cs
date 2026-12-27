namespace Fastasys.ApiService.Modules.OrganizerAreas.Contracts;

public static class OrganizerAreaIds
{
    // Legacy IDs are preserved so activity and signup policies continue to distinguish these two system areas.
    public const int ScenarioAuthorId = 1;
    public const int BoardGameDesignerId = 2;
}

public record OrganizerAreaDto(int Id, string NameDanish, string? NameEnglish);
public record OrganizerAreaFact(int Id, string NameDanish, string? NameEnglish, string? Subcategory, bool IsArchived);
public record AreaMembership(int AreaId, bool IsOrganizer);

public interface IOrganizerAreaFacts
{
    Task<bool> IsActiveAsync(int areaId, CancellationToken ct = default);
    Task<IReadOnlyList<OrganizerAreaDto>> ReadActiveAsync(CancellationToken ct);
    Task<IReadOnlyList<OrganizerAreaFact>> ReadAsync(int[]? areaIds, CancellationToken ct);
    Task<OrganizerAreaFact?> FindAsync(int areaId, CancellationToken ct);
    Task<IReadOnlyList<AreaMembership>> ReadMembershipsAsync(int userId, int year, CancellationToken ct);
}
