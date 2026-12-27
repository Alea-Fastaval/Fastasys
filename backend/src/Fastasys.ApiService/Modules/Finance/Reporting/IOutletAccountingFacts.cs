namespace Fastasys.ApiService.Modules.Finance.Reporting;

public record OutletAccountingFact(string Outlet, string Product, int Quantity, decimal Amount);

public interface IOutletAccountingFacts
{
    Task<IReadOnlyList<OutletAccountingFact>> ReadAsync(CancellationToken ct);
}
