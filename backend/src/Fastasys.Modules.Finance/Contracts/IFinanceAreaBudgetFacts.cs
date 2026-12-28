namespace Fastasys.ApiService.Modules.Finance.Contracts;

public record AreaBudgetFact(int ScopeId, string Stage, int ApprovedRevision);

public interface IFinanceAreaBudgetFacts
{
    Task<IReadOnlyList<AreaBudgetFact>> ReadYearAsync(int year, CancellationToken ct);
    Task<IReadOnlySet<int>> ReadAreaIdsAsync(CancellationToken ct);
    Task<bool> HasBudgetAsync(int areaId, CancellationToken ct);
}
