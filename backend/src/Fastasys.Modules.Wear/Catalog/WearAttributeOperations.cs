using Fastasys.ApiService.Modules.Wear.Contracts;
using Fastasys.Modules.Wear.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Wear.Catalog;

internal sealed class WearAttributeOperations(WearDbContext db) : IWearAttributes
{
    // WearModel::getAttributes: the attributes by kind (model, design, color, size) and then position
    public async Task<IReadOnlyList<WearAttributeDto>> GetAll()
    {
        var attributes = await db.WearAttributes.AsNoTracking().ToListAsync();
        return attributes
                .OrderBy(a => a.Kind)
                .ThenBy(a => a.Position)
                .ThenBy(a => a.Id)
                .Select(WearTypeOperations.ToDto)
                .ToList();
    }

    // A new attribute goes last in its kind (MAX(position) + 1)
    public async Task<WearCatalogResult<WearAttributeDto>> Create(CreateWearAttributeDto dto)
    {
        if (dto.Kind is not { } kind || !Enum.IsDefined(kind))
            return new(WearCatalogStatus.Invalid, Error: new { message = "Unknown attribute kind" });

        var (isValid, error) = Validate(dto);
        if (!isValid)
            return new(WearCatalogStatus.Invalid, Error: new { message = error });

        var attribute = new WearAttribute
        {
            Kind = kind,
            NameDanish = dto.NameDanish ?? string.Empty,
            NameEnglish = dto.NameEnglish ?? string.Empty,
            Position = (await db.WearAttributes.Where(a => a.Kind == kind).MaxAsync(a => (int?)a.Position) ?? 0) + 1,
        };
        db.WearAttributes.Add(attribute);
        await db.SaveChangesAsync();


        return new(WearCatalogStatus.Ok, WearTypeOperations.ToDto(attribute));
    }

    public async Task<WearCatalogResult<WearAttributeDto>> Update(int id, UpdateWearAttributeDto dto)
    {
        var attribute = await db.WearAttributes.FindAsync(id);
        if (attribute == null)
            return new(WearCatalogStatus.Missing, Error: new { message = "Wear attribute not found" });

        var (isValid, error) = Validate(dto);
        if (!isValid)
            return new(WearCatalogStatus.Invalid, Error: new { message = error });

        attribute.NameDanish = dto.NameDanish ?? string.Empty;
        attribute.NameEnglish = dto.NameEnglish ?? string.Empty;
        await db.SaveChangesAsync();


        return new(WearCatalogStatus.Ok, WearTypeOperations.ToDto(attribute));
    }

    // The previous system checks nothing; the names are as long as the schema allows
    public static (bool IsValid, string Error) Validate(WearAttributeFieldsDto dto)
    {
        if (
            (dto.NameDanish?.Length ?? 0) > WearAttribute.MaxNameLength
            || (dto.NameEnglish?.Length ?? 0) > WearAttribute.MaxNameLength
        )
            return (false, $"A name can be at most {WearAttribute.MaxNameLength} characters");

        return (true, string.Empty);
    }
}
