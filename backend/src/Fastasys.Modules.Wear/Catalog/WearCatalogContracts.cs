using Fastasys.ApiService.Modules.Wear.Contracts;
using System.Text.Json.Serialization;

namespace Fastasys.ApiService.Modules.Wear.Catalog;

// A row of the previous system's "Wear-typer" (wear/showwear): Id, Navn, Beskrivelse and the order (Rækkefølge)
public record WearTypeSummaryDto(int Id, string NameDanish, string DescriptionDanish, int Position, string NameEnglish, string DescriptionEnglish);

// A wear attribute (the previous system wear_attributes): its kind, Danish and English name, and its place within the kind
public record WearAttributeDto(int Id, WearAttributeKind Kind, string NameDanish, string NameEnglish, int Position);

// A price of a wear type: the participant category ("Brugerkategori") and the price ("Pris"). OrderCount is how many
// orders were made at the price (annulled participants' too); an ordered price can't be removed.
public record WearPriceDto(int Id, int ParticipantCategoryId, string CategoryName, int Price, int OrderCount);

// An image shown for the wear type, for one of its attributes or for all of them ("Alle", AttributeId null)
public record WearImageLinkDto(int WearImageId, int? AttributeId);

// The previous system wear/viswear/:id: and the edit form: the fields, the variants (each one's attributes in the order model,
// design, color, size, each kind by position), the prices in the order they were added, the image links, and how many
// orders the type has (annulled participants' too), which stop it from being deleted.
public record WearTypeDto(
    int Id,
    string NameDanish,
    string NameEnglish,
    string DescriptionDanish,
    string DescriptionEnglish,
    int MaxOrder,
    bool IsRequired,
    IReadOnlyList<IReadOnlyList<WearAttributeDto>> Variants,
    IReadOnlyList<WearPriceDto> Prices,
    IReadOnlyList<WearImageLinkDto> ImageLinks,
    int OrderCount
);

// The fields of the previous system create/edit form (wear/createwear, wear/editwear/:id:): Navn, Beskrivelse, Engelsk titel,
// Engelsk beskrivelse, Maks bestilling, Påkrævet, Varianter (each variant a list of attribute ids), the image links and
// the prices ("Wear priser"), one per participant category.
public abstract record WearTypeFieldsDto
{
    public string? NameDanish { get; init; }
    public string? NameEnglish { get; init; }
    public string? DescriptionDanish { get; init; }
    public string? DescriptionEnglish { get; init; }
    public int? MaxOrder { get; init; }
    public bool IsRequired { get; init; }
    public IReadOnlyList<IReadOnlyList<int>>? Variants { get; init; }
    public IReadOnlyList<WearPriceFieldsDto>? Prices { get; init; }
    public IReadOnlyList<WearImageLinkDto>? ImageLinks { get; init; }
}

public record CreateWearTypeDto : WearTypeFieldsDto;

public record UpdateWearTypeDto : WearTypeFieldsDto;

public record WearPriceFieldsDto(int? ParticipantCategoryId, int? Price);

[JsonConverter(typeof(JsonStringEnumConverter<MoveDirection>))]
public enum MoveDirection
{
    Up,
    Down,
}

// The up and down arrows of "Wear-typer"
public record MoveWearTypeDto(MoveDirection? Direction);

public enum WearCatalogStatus { Ok, Created, Deleted, NoContent, Missing, Invalid, Conflict }
public record WearCatalogResult<T>(WearCatalogStatus Status, T? Value = default, object? Error = null);

public static class WearVariantGroups
{
    public static IReadOnlyList<IReadOnlyList<WearAttributeDto>> Group(IEnumerable<(int Variant, WearAttributeDto Attribute)> attributes) =>
        attributes.GroupBy(v => v.Variant).OrderBy(g => g.Key)
            .Select(g => (IReadOnlyList<WearAttributeDto>)g.Select(v => v.Attribute).OrderBy(a => a.Kind)
                .ThenBy(a => a.Position).ThenBy(a => a.Id).ToList()).ToList();
}

public interface IWearTypeOperations
{
    Task<IReadOnlyList<WearTypeSummaryDto>> GetAll();
    Task<WearCatalogResult<WearTypeDto>> Get(int id);
    Task<WearCatalogResult<WearTypeDto>> Create(CreateWearTypeDto dto);
    Task<WearCatalogResult<WearTypeDto>> Update(int id, UpdateWearTypeDto dto);
    Task<WearCatalogResult<object>> Delete(int id);
    Task<WearCatalogResult<object>> Move(int id, MoveWearTypeDto dto);
}
