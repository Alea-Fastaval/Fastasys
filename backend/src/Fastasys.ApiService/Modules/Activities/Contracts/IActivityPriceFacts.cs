namespace Fastasys.ApiService.Modules.Activities.Contracts;

public interface IActivityPriceFacts
{
    Task<(decimal Wishes, decimal Assigned)> ReadAsync(int participantId, int? organizerAreaId, int? gameActivityId, CancellationToken ct);
    Task<IReadOnlyDictionary<int, decimal>> ReadActiveWishesAsync(CancellationToken ct);
}
