namespace Fastasys.ApiService.Modules.Outlets.Contracts;

public interface IOutletSalesHistory
{
    Task DetachParticipantLinksAsync(System.Data.Common.DbTransaction? transaction, CancellationToken ct);
}
