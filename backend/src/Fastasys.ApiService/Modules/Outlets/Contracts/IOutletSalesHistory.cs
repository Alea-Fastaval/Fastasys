namespace Fastasys.ApiService.Modules.Outlets.Contracts;

public interface IOutletSalesHistory
{
    Task StageDetachParticipantLinksAsync(CancellationToken ct);
}
