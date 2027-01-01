using Fastasys.ApiService.Modules.Wear.Domain;
using Fastasys.Modules.Wear.Persistence;
using Microsoft.EntityFrameworkCore;
using Fastasys.Persistence;

namespace Fastasys.ApiService.Modules.Wear.Catalog;

internal sealed class WearTypeOperations(WearDbContext db) : IWearTypeOperations
{
    private const string NotFoundMessage = "Wear type not found";

    // The previous system wear/showwear ("Wear-typer"): the wear types by position (Wear's default order)
    public async Task<IReadOnlyList<WearTypeSummaryDto>> GetAll() =>
        await db
                .WearTypes.AsNoTracking()
                .OrderBy(w => w.Position)
                .ThenBy(w => w.Id)
                .Select(w => new WearTypeSummaryDto(w.Id, w.NameDanish, w.DescriptionDanish, w.Position, w.NameEnglish, w.DescriptionEnglish))
                .ToListAsync();

    // The previous system wear/viswear/:id:
    public async Task<WearCatalogResult<WearTypeDto>> Get(int id)
    {
        var dto = await LoadDtoAsync(db, id);
        return dto == null ? new(WearCatalogStatus.Missing, Error: new { message = NotFoundMessage }) : new(WearCatalogStatus.Ok, dto);
    }

    // The previous system wear/createwear ("Opret wear-type"). A new type goes last (MAX(position) + 1).
    public async Task<WearCatalogResult<WearTypeDto>> Create(CreateWearTypeDto dto)
    {
        var (isValid, error) = await ValidateAsync(dto);
        if (!isValid)
            return new(WearCatalogStatus.Invalid, Error: new { message = error });

        var wear = new WearType { Position = (await db.WearTypes.MaxAsync(w => (int?)w.Position) ?? 0) + 1 };
        Apply(wear, dto);
        foreach (var price in dto.Prices ?? [])
        {
            wear.Prices.Add(
                new WearPrice { ParticipantCategoryId = price.ParticipantCategoryId!.Value, Price = price.Price!.Value }
            );
        }

        ApplyVariants(wear, dto);
        ApplyImageLinks(wear, dto);
        db.WearTypes.Add(wear);
        await db.SaveChangesAsync();


        return new(WearCatalogStatus.Created, await LoadDtoAsync(db, wear.Id));
    }

    // The previous system wear/editwear/:id: ("Opdater"). The prices are matched by category: a listed category's price is changed
    // or added, and an unlisted one is removed. Removing a price that participants have ordered is refused; in the previous system
    // the foreign key gave an error page (fixed 2026-11-26). The variants and image links are replaced.
    public async Task<WearCatalogResult<WearTypeDto>> Update(int id, UpdateWearTypeDto dto)
    {
        // A price-only/variant-only edit may not otherwise update the parent row. Take the same
        // exclusive type fence that public signup reads with FOR SHARE, before any reads/writes.
        await using var tx = await PostgresWriteLock.AcquireAsync(db, $"""SELECT 1 FROM wear_types WHERE "Id" = {id} FOR UPDATE""");
        var wear = await db
            .WearTypes.Include(w => w.Prices)
                .ThenInclude(p => p.ParticipantCategory)
            .Include(w => w.VariantAttributes)
            .Include(w => w.ImageLinks)
            .FirstOrDefaultAsync(w => w.Id == id);
        if (wear == null)
            return new(WearCatalogStatus.Missing, Error: new { message = NotFoundMessage });

        var (isValid, error) = await ValidateAsync(dto);
        if (!isValid)
            return new(WearCatalogStatus.Invalid, Error: new { message = error });

        var posted = (dto.Prices ?? []).ToDictionary(p => p.ParticipantCategoryId!.Value, p => p.Price!.Value);
        var removed = wear.Prices.Where(p => !posted.ContainsKey(p.ParticipantCategoryId)).ToList();
        var removedIds = removed.Select(p => p.Id).ToList();
        var ordered = await db
            .ParticipantWearOrders.Where(o => removedIds.Contains(o.WearPriceId))
            .Select(o => o.WearPriceId)
            .FirstOrDefaultAsync();
        if (ordered != 0)
            return new(WearCatalogStatus.Conflict, Error: PriceOrdered(removed.First(p => p.Id == ordered).ParticipantCategory.Name));

        Apply(wear, dto);
        foreach (var (categoryId, price) in posted)
        {
            var existing = wear.Prices.FirstOrDefault(p => p.ParticipantCategoryId == categoryId);
            if (existing != null)
                existing.Price = price;
            else
                wear.Prices.Add(new WearPrice { ParticipantCategoryId = categoryId, Price = price });
        }

        db.WearPrices.RemoveRange(removed);
        ApplyVariants(wear, dto);
        ApplyImageLinks(wear, dto);

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // A participant ordered at a removed price at the same time (the foreign key is RESTRICT), or an attribute or
            // image went away
            return new(WearCatalogStatus.Conflict, Error: new { message = "The wear type was changed at the same time; try again" });
        }


        if (tx is not null) await tx.CommitAsync();
        return new(WearCatalogStatus.Ok, await LoadDtoAsync(db, id));
    }

    // The previous system wear/deletewear/:id:: refused while the type has orders ("Denne wear type har allerede N bestillinger");
    // its prices, variants and image links go with it
    public async Task<WearCatalogResult<object>> Delete(int id)
    {
        await using var tx = await PostgresWriteLock.AcquireAsync(db, $"""SELECT 1 FROM wear_types WHERE "Id" = {id} FOR UPDATE""");
        var wear = await db
            .WearTypes.Include(w => w.Prices)
            .Include(w => w.VariantAttributes)
            .Include(w => w.ImageLinks)
            .FirstOrDefaultAsync(w => w.Id == id);
        if (wear == null)
            return new(WearCatalogStatus.Missing, Error: new { message = NotFoundMessage });

        var orderCount = await db.ParticipantWearOrders.CountAsync(o => o.WearPrice.WearTypeId == id);
        if (orderCount > 0)
            return new(WearCatalogStatus.Conflict, Error: InUse(orderCount));

        db.WearTypes.Remove(wear);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // A participant ordered it at the same time
            return new(WearCatalogStatus.Conflict, Error: InUse(await db.ParticipantWearOrders.CountAsync(o => o.WearPrice.WearTypeId == id)));
        }


        if (tx is not null) await tx.CommitAsync();
        return new(WearCatalogStatus.Deleted);
    }

    // The previous system wear/showwear/ajax (switch_row): swaps the type's position with the type above or below it. At the top
    // or bottom nothing happens, like the previous system.
    public async Task<WearCatalogResult<object>> Move(int id, MoveWearTypeDto dto)
    {
        if (dto.Direction is not { } direction || !Enum.IsDefined(direction))
            return new(WearCatalogStatus.Invalid, Error: new { message = "Direction must be Up or Down" });

        var types = await db.WearTypes.OrderBy(w => w.Position).ThenBy(w => w.Id).ToListAsync();
        var index = types.FindIndex(w => w.Id == id);
        if (index < 0)
            return new(WearCatalogStatus.Missing, Error: new { message = NotFoundMessage });

        var otherIndex = direction == MoveDirection.Up ? index - 1 : index + 1;
        if (otherIndex < 0 || otherIndex >= types.Count)
            return new(WearCatalogStatus.NoContent);

        // The previous system swapped the two positions. The types are numbered 1, 2, 3, ... first, so two types with the same
        // position still change places.
        (types[index], types[otherIndex]) = (types[otherIndex], types[index]);
        for (var i = 0; i < types.Count; i++)
        {
            types[i].Position = i + 1;
        }

        await db.SaveChangesAsync();

        return new(WearCatalogStatus.NoContent, true);
    }

    // The type as the show page and the form need it
    public static async Task<WearTypeDto?> LoadDtoAsync(WearDbContext db, int id)
    {
        var wear = await db
            .WearTypes.AsNoTracking()
            .Include(w => w.Prices)
                .ThenInclude(p => p.ParticipantCategory)
            .Include(w => w.VariantAttributes)
                .ThenInclude(v => v.Attribute)
            .Include(w => w.ImageLinks)
            .FirstOrDefaultAsync(w => w.Id == id);
        if (wear == null)
            return null;

        var priceIds = wear.Prices.Select(p => p.Id).ToList();
        var orderCounts = await db
            .ParticipantWearOrders.Where(o => priceIds.Contains(o.WearPriceId))
            .GroupBy(o => o.WearPriceId)
            .Select(g => new { WearPriceId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(c => c.WearPriceId, c => c.Count);

        return new WearTypeDto(
            wear.Id,
            wear.NameDanish,
            wear.NameEnglish,
            wear.DescriptionDanish,
            wear.DescriptionEnglish,
            wear.MaxOrder,
            wear.IsRequired,
            Variants(wear.VariantAttributes),
            wear.Prices.OrderBy(p => p.Id)
                .Select(p => new WearPriceDto(
                    p.Id,
                    p.ParticipantCategoryId,
                    p.ParticipantCategory.Name,
                    p.Price,
                    orderCounts.GetValueOrDefault(p.Id)
                ))
                .ToList(),
            wear.ImageLinks.OrderBy(l => l.Id).Select(l => new WearImageLinkDto(l.WearImageId, l.AttributeId)).ToList(),
            orderCounts.Values.Sum()
        );
    }

    // Wear::getVariants: the variants in number order, each one's attributes by kind (model, design, color, size) and
    // then position
    public static IReadOnlyList<IReadOnlyList<WearAttributeDto>> Variants(IEnumerable<WearVariantAttribute> attributes) =>
        WearVariantGroups.Group(attributes.Select(row => (row.Variant, ToDto(row.Attribute))));

    public static WearAttributeDto ToDto(WearAttribute a) => new(a.Id, a.Kind, a.NameDanish, a.NameEnglish, a.Position);

    // The reasons tell the page which message to show
    private static object InUse(int orderCount) =>
        new
        {
            message = "Participants have ordered the wear type, so it can't be deleted",
            reason = "inUse",
            orderCount,
        };

    private static object PriceOrdered(string categoryName) =>
        new
        {
            message = "Participants have ordered at the price, so it can't be removed",
            reason = "priceOrdered",
            categoryName,
        };

    private async Task<(bool IsValid, string Error)> ValidateAsync(WearTypeFieldsDto dto)
    {
        var categoryIds = (await db.ParticipantCategories.Select(c => c.Id).ToListAsync()).ToHashSet();
        var attributeIds = (await db.WearAttributes.Select(a => a.Id).ToListAsync()).ToHashSet();
        var imageIds = (await db.WearImages.Select(i => i.Id).ToListAsync()).ToHashSet();
        return WearCatalogRules.Validate(dto, categoryIds, attributeIds, imageIds, WearType.MaxNameLength);
    }

    private static void Apply(WearType wear, WearTypeFieldsDto dto)
    {
        wear.NameDanish = dto.NameDanish!;
        wear.NameEnglish = dto.NameEnglish ?? string.Empty;
        wear.DescriptionDanish = dto.DescriptionDanish ?? string.Empty;
        wear.DescriptionEnglish = dto.DescriptionEnglish ?? string.Empty;
        wear.MaxOrder = dto.MaxOrder ?? 0;
        wear.IsRequired = dto.IsRequired;
    }

    // The previous system numbers the variants by their place on the form; a variant with nothing ticked is dropped. Rows that stay
    // are kept, so the same key is never deleted and added again.
    private void ApplyVariants(WearType wear, WearTypeFieldsDto dto)
    {
        var wanted = new HashSet<(int Variant, int AttributeId)>();
        var number = 0;
        foreach (var variant in dto.Variants ?? [])
        {
            var attributeIds = variant.Distinct().ToList();
            if (attributeIds.Count == 0)
                continue;

            foreach (var attributeId in attributeIds)
            {
                wanted.Add((number, attributeId));
            }

            number++;
        }

        foreach (var old in wear.VariantAttributes.Where(v => !wanted.Contains((v.Variant, v.AttributeId))).ToList())
        {
            wear.VariantAttributes.Remove(old);
            db.WearVariantAttributes.Remove(old);
        }

        foreach (var (variant, attributeId) in wanted)
        {
            if (!wear.VariantAttributes.Any(v => v.Variant == variant && v.AttributeId == attributeId))
                wear.VariantAttributes.Add(new WearVariantAttribute { Variant = variant, AttributeId = attributeId });
        }
    }

    private void ApplyImageLinks(WearType wear, WearTypeFieldsDto dto)
    {
        var wanted = (dto.ImageLinks ?? []).ToHashSet();
        foreach (var old in wear.ImageLinks.Where(l => !wanted.Contains(new(l.WearImageId, l.AttributeId))).ToList())
        {
            wear.ImageLinks.Remove(old);
            db.WearImageLinks.Remove(old);
        }

        foreach (var link in wanted)
        {
            if (!wear.ImageLinks.Any(l => l.WearImageId == link.WearImageId && l.AttributeId == link.AttributeId))
                wear.ImageLinks.Add(
                    new WearImageLink { WearImageId = link.WearImageId, AttributeId = link.AttributeId }
                );
        }
    }
}
