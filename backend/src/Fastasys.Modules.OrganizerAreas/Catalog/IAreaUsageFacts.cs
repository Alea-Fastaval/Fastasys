namespace Fastasys.ApiService.Modules.OrganizerAreas.Catalog;

public sealed record AreaBudgetState(string Stage, int ApprovedRevision);
public sealed record AreaUsage(IReadOnlyDictionary<int, AreaBudgetState> BudgetsThisYear,
    IReadOnlySet<int> AreasWithBudgets, IReadOnlySet<int> AreasWithParticipants);

public interface IAreaUsageFacts
{
    Task<AreaUsage> ReadAsync(int year, CancellationToken ct);
    Task<bool> HasBudgetOrParticipantsAsync(int areaId, CancellationToken ct);
}
