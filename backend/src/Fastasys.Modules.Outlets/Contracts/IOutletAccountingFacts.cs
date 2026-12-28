namespace Fastasys.ApiService.Modules.Outlets.Contracts;

public record OutletAccountingFact(string Outlet, string Product, int Quantity, decimal Amount);

public interface IOutletAccountingFacts
{
    Task<IReadOnlyList<OutletAccountingFact>> ReadAsync(CancellationToken ct);
}
