namespace Fastasys.ApiService.Modules.Wear.Contracts;

public sealed record WearPriceOption(int Id, int Price);

// A wear type with its price per participant category and its variants. IsRequired: the participant must order it
// when it has a price for them.
public sealed record WearOption(
    int Id,
    int MaxOrder,
    IReadOnlyDictionary<int, WearPriceOption> PricesByCategory,
    IReadOnlyList<WearRules.VariantAttribute> Variants,
    bool IsRequired
);

public sealed record PlannedWearOrder(int WearPriceId, int Amount, IReadOnlyList<int> AttributeIds, int? IssuedOrderId = null);
