namespace Fastasys.ApiService.Modules.Food.Distribution;

public record FoodPortionRequest(Guid RequestId, int ParticipantId, int FoodTypeId);
public record FoodTransferRequest(int BuyerId);
public record FoodParticipantOrder(int FoodTypeId, int Ordered, int HandedOut, int Offered)
{
    public int Remaining => Ordered - HandedOut - Offered;
}

public interface IPortionOperations
{
    Task<IReadOnlyList<FoodParticipantOrder>?> ReadParticipantOrdersAsync(int servingId, int participantId, CancellationToken ct);
    Task<PortionResult> HandOut(int servingId, FoodPortionRequest request, CancellationToken ct);
    Task<PortionResult> UndoHandout(int servingId, Guid id, CancellationToken ct);
    Task<PortionResult> CreateOffer(int servingId, FoodPortionRequest request, CancellationToken ct);
    Task<PortionResult> TransferOffer(int servingId, Guid id, FoodTransferRequest request, CancellationToken ct);
    Task<PortionResult> CancelOffer(int servingId, Guid id, CancellationToken ct);
}
