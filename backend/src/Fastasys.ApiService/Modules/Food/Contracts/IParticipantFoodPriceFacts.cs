namespace Fastasys.ApiService.Modules.Food.Contracts;

public interface IParticipantFoodPriceFacts
{
    Task<IReadOnlyList<FoodOrder>> ReadPricesAsync(int participantId, CancellationToken ct);
}
