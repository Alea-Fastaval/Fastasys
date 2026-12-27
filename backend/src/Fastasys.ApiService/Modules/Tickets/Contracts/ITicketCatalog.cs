namespace Fastasys.ApiService.Modules.Tickets.Contracts;

public interface ITicketCatalog
{
    Task<IReadOnlyList<TicketOption>> ReadOfferedAsync(CancellationToken ct);
    Task<int?> ReadOfferedBankFeeAsync(CancellationToken ct);
    Task<int> CountActiveBusTicketsAsync(CancellationToken ct);
}
