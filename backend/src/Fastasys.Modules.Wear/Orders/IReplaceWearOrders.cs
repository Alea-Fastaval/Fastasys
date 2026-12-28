using Fastasys.ApiService.Modules.Wear.Contracts;

namespace Fastasys.ApiService.Modules.Wear.Orders;

public interface IReplaceWearOrders
{
    Task<ReplaceWearResult> ExecuteAsync(int participantId, UpdateParticipantWearDto dto);
}
