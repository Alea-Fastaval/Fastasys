namespace Fastasys.ApiService.Modules.Activities.Contracts;

public record ActivityAccountingFact(string Name, string? NameEnglish, int Quantity, decimal Amount);

public interface IActivityPriceFacts
{
    Task<(decimal Wishes, decimal Assigned)> ReadAsync(int participantId, int? organizerAreaId, int? gameActivityId, CancellationToken ct);
    Task<IReadOnlyList<ActivityAccountingFact>> ReadAccountingAsync(CancellationToken ct);
    Task<IReadOnlyDictionary<int, decimal>> ReadActiveWishesAsync(CancellationToken ct);
}
