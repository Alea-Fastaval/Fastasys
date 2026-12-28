using Fastasys.ApiService.Modules.Food.Catalog;
using Fastasys.ApiService.Modules.Food.Contracts;

namespace Fastasys.ApiService.Modules.Food.Orders;

public interface IReplaceParticipantOrders
{
    Task<ParticipantOrderResult> ExecuteAsync(int participantId, IReadOnlyList<ParticipantFoodOrderFieldsDto>? posted, CancellationToken ct);
}

public interface IServingOrderOperations
{
    Task<ServingOrderResult> SetOrder(int id, SetFoodOrderDto request, CancellationToken ct);
    Task<ServingOrderResult> OrderFood(OrderFoodDto request, CancellationToken ct);
}
