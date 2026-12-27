using Fastasys.ApiService.Modules.Wear.Contracts;

namespace Fastasys.ApiService.Modules.Wear.Domain;

internal static class WearOrderRules
{
    // Returns whether the posted orders are valid and, if not, why. Invalid input is expected, so it never throws.
    // currentIds are the participant's order ids; prices maps the known price ids to their wear type; variants holds
    // each wear type's variant attributes (missing for a type without variants).
    public static (bool IsValid, string Error) Validate(
        IReadOnlyList<ParticipantWearOrderFieldsDto> orders,
        IReadOnlySet<int> currentIds,
        IReadOnlyDictionary<int, int> prices,
        IReadOnlyDictionary<int, WearRules.Attribute> attributes,
        IReadOnlyDictionary<int, IReadOnlyCollection<WearRules.VariantAttribute>> variants
    )
    {
        var keptIds = new HashSet<int>();
        foreach (var order in orders)
        {
            // The previous system's page added a new order only with an amount above 0, but saved whatever it was sent
            if (order.Amount is null or < 1)
                return (false, "The amount must be a whole number of 1 or more");

            if (order.Id is { } id)
            {
                if (!currentIds.Contains(id))
                    return (false, "Unknown wear order");
                if (!keptIds.Add(id))
                    return (false, "A wear order is listed twice");
                continue;
            }

            if (order.WearPriceId is not { } priceId || !prices.TryGetValue(priceId, out var wearTypeId))
                return (false, "Unknown wear price");

            var chosen = new List<WearRules.Attribute>();
            foreach (var attributeId in order.AttributeIds ?? [])
            {
                if (!attributes.TryGetValue(attributeId, out var attribute))
                    return (false, "Unknown wear attribute");
                chosen.Add(attribute);
            }

            if (!WearRules.MatchesVariant(chosen, variants.GetValueOrDefault(wearTypeId) ?? []))
                return (false, "The attributes aren't a choice in one of the wear type's variants");
        }

        return (true, string.Empty);
    }

}
