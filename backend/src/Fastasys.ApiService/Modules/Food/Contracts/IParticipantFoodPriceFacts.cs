namespace Fastasys.ApiService.Modules.Food.Contracts;

public record FoodAccountingFact(string Name, string? NameEnglish, int Quantity, decimal Gross, int DiscountQuantity, decimal Discount);

public interface IParticipantFoodPriceFacts
{
    Task<IReadOnlyList<FoodAccountingFact>> ReadAccountingAsync(CancellationToken ct);
    Task<IReadOnlyDictionary<int, decimal>> ReadActiveChargesAsync(IReadOnlySet<int> financialSupport, CancellationToken ct);
    Task<IReadOnlyList<FoodOrder>> ReadPricesAsync(int participantId, CancellationToken ct);
}
