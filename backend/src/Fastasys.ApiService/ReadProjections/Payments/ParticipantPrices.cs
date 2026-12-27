using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Modules.Wear.Contracts;

namespace Fastasys.ApiService.ReadProjections.Payments;

internal sealed class ParticipantPrices(IParticipantTicketFacts tickets, IParticipantFoodPriceFacts food,
    IWearOrderFacts wear, IActivityPriceFacts activities) : IPaymentPriceFacts
{
    public async Task<ParticipantPriceDto> ReadAsync(int participantId, decimal originalPrice, bool financialSupport,
        int? organizerAreaId, int? gameActivityId, CancellationToken ct)
    {
        var ticketRows = await tickets.ReadPricesAsync(participantId, ct);
        var foodRows = await food.ReadPricesAsync(participantId, ct);
        var wearCharge = await wear.ReadChargeAsync(participantId);
        var (wishes, assigned) = await activities.ReadAsync(participantId, organizerAreaId, gameActivityId, ct);

        return new ParticipantPriceDto(originalPrice, TicketPriceRules.Entry(ticketRows),
            MealPriceRules.Food(foodRows, financialSupport), wearCharge, wishes, assigned,
            TicketPriceRules.Other(ticketRows), TicketPriceRules.Alea(ticketRows));
    }

    public async Task<IReadOnlyDictionary<int, decimal>> ReadActiveSignupPricesAsync(IReadOnlySet<int> financialSupport, CancellationToken ct)
    {
        var prices = new Dictionary<int, decimal>();
        foreach (var row in await tickets.ReadActiveChargesAsync(ct)) Add(row.Key, row.Value);
        foreach (var row in await wear.ReadActiveChargesAsync(ct)) Add(row.Id, row.Amount);
        foreach (var row in await activities.ReadActiveWishesAsync(ct)) Add(row.Key, row.Value);
        foreach (var row in await food.ReadActiveChargesAsync(financialSupport, ct)) Add(row.Key, row.Value);
        return prices;

        void Add(int id, decimal amount) => prices[id] = prices.GetValueOrDefault(id) + amount;
    }
}
