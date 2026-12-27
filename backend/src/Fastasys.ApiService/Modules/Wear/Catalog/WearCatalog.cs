using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Wear.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Wear.Catalog;

internal sealed class WearCatalog(FastasysDbContext db) : IWearCatalog
{
    public async Task<WearSignupOptions> ReadOptionsAsync(CancellationToken ct)
    {
        var wearTypes = await db
            .WearTypes.AsNoTracking()
            .Include(type => type.Prices)
            .Include(type => type.VariantAttributes)
                .ThenInclude(variant => variant.Attribute)
            .AsSplitQuery()
            .ToListAsync(ct);
        var wearAttributes = await db.WearAttributes.AsNoTracking().ToListAsync(ct);

        return new(
            wearTypes.ToDictionary(
                type => type.Id,
                type => new WearOption(
                    type.Id,
                    type.MaxOrder,
                    type.Prices.ToDictionary(
                        price => price.ParticipantCategoryId,
                        price => new WearPriceOption(price.Id, price.Price)
                    ),
                    type.VariantAttributes.Select(variant => new WearRules.VariantAttribute(
                            variant.Variant,
                            ToRule(variant.Attribute)
                        ))
                        .ToList(),
                    type.IsRequired
                )
            ),
            wearAttributes.ToDictionary(attribute => attribute.Id, ToRule)
        );
    }

    private static WearRules.Attribute ToRule(WearAttribute attribute) => new(attribute.Id, attribute.Kind, attribute.NameDanish, attribute.Position);
    public async Task<IReadOnlyList<SignupWearDto>> ReadPublicTypesAsync(CancellationToken ct)
    {
        var types = await db
            .WearTypes.AsNoTracking()
            .Include(type => type.Prices)
            .Include(type => type.VariantAttributes)
                .ThenInclude(variant => variant.Attribute)
            .Include(type => type.ImageLinks)
            .AsSplitQuery()
            .OrderBy(type => type.Id)
            .ToListAsync(ct);

        return types.Select(ToWearDto).ToList();
    }

    public async Task<WearSignupImage?> ReadPublicImageAsync(int id, CancellationToken ct)
    {
        return await db
            .WearImages.AsNoTracking()
            .Where(image => image.Id == id && db.WearImageLinks.Any(link => link.WearImageId == id))
            .Select(image => new WearSignupImage(image.Data, image.ContentType))
            .FirstOrDefaultAsync(ct);
    }
    private static SignupWearDto ToWearDto(WearType type) =>
        new(
            type.Id,
            Texts(type.NameEnglish, type.NameDanish),
            Texts(type.DescriptionEnglish, type.DescriptionDanish),
            type.Position,
            type.Prices.OrderBy(price => price.Id)
                .Select(price => new SignupWearPriceDto(price.ParticipantCategoryId, price.Price))
                .ToList(),
            type.MaxOrder,
            type.IsRequired,
            type.VariantAttributes.GroupBy(variant => variant.Variant)
                .OrderBy(variant => variant.Key)
                .Select(variant => new SignupWearVariantDto(
                    variant.Key,
                    variant
                        .GroupBy(entry => entry.Attribute.Kind)
                        .OrderBy(kind => kind.Key)
                        .Select(kind => new SignupWearAttributeKindDto(
                            kind.Key,
                            kind.Select(entry => entry.Attribute)
                                .OrderBy(attribute => attribute.Position)
                                .ThenBy(attribute => attribute.Id)
                                .Select(attribute => new SignupWearAttributeDto(
                                    attribute.Id,
                                    Texts(attribute.NameEnglish, attribute.NameDanish),
                                    attribute.Position
                                ))
                                .ToList()
                        ))
                        .ToList()
                ))
                .ToList(),
            type.ImageLinks.GroupBy(link => link.WearImageId)
                .OrderBy(image => image.Key)
                .Select(image => new SignupWearImageDto(
                    image.Key,
                    image.Any(link => link.AttributeId == null),
                    image
                        .Where(link => link.AttributeId != null)
                        .Select(link => link.AttributeId!.Value)
                        .Distinct()
                        .Order()
                        .ToList()
                ))
                .ToList()
        );

    private static WearSignupTexts Texts(string? english, string? danish) => new(english, danish);
}
