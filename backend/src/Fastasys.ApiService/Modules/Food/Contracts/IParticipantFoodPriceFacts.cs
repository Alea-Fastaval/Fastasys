namespace Fastasys.ApiService.Modules.Food.Contracts;

public interface IParticipantFoodPriceFacts
{
    Task<IReadOnlyDictionary<int, decimal>> ReadActiveChargesAsync(IReadOnlySet<int> financialSupport, CancellationToken ct);
    Task<IReadOnlyList<FoodOrder>> ReadPricesAsync(int participantId, CancellationToken ct);
}
