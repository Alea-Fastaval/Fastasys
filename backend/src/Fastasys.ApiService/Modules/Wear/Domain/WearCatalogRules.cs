using Fastasys.ApiService.Modules.Wear.Catalog;

namespace Fastasys.ApiService.Modules.Wear.Domain;

public static class WearCatalogRules
{
    // Returns whether the form fields are valid and, if not, why. Invalid input is expected, so it never throws.
    public static (bool IsValid, string Error) Validate(
        WearTypeFieldsDto dto,
        IReadOnlySet<int> categoryIds,
        IReadOnlySet<int> attributeIds,
        IReadOnlySet<int> imageIds,
        int maxNameLength
    )
    {
        // The previous system refuses a navn that PHP's empty() calls empty, which includes "0"
        if (string.IsNullOrEmpty(dto.NameDanish) || dto.NameDanish == "0")
            return (false, "The name is required");
        if (dto.NameDanish.Length > maxNameLength)
            return (false, $"The name can be at most {maxNameLength} characters");
        if ((dto.NameEnglish?.Length ?? 0) > maxNameLength)
            return (false, $"The English title can be at most {maxNameLength} characters");

        // The previous system saved an empty Maks bestilling as 0 and didn't check the rest (fixed 2026-11-26)
        if (dto.MaxOrder is < 0)
            return (false, "Maks bestilling must be a whole number of 0 or more");

        var prices = dto.Prices ?? [];
        foreach (var price in prices)
        {
            if (price.ParticipantCategoryId is not { } categoryId || !categoryIds.Contains(categoryId))
                return (false, "Unknown participant category");
            // The previous system took any text as a price (fixed 2026-11-26)
            if (price.Price is null or < 0)
                return (false, "Price must be a whole number of 0 or more");
        }

        // The previous system wearpriser: unique (wear_id, brugerkategori_id)
        if (prices.Select(p => p.ParticipantCategoryId).Distinct().Count() != prices.Count)
            return (false, "A participant category can have only one price");

        if ((dto.Variants ?? []).Any(v => v == null || v.Any(a => !attributeIds.Contains(a))))
            return (false, "Unknown wear attribute");

        foreach (var link in dto.ImageLinks ?? [])
        {
            if (!imageIds.Contains(link.WearImageId))
                return (false, "Unknown wear image");
            if (link.AttributeId is { } attributeId && !attributeIds.Contains(attributeId))
                return (false, "Unknown wear attribute");
        }

        return (true, string.Empty);
    }

}
