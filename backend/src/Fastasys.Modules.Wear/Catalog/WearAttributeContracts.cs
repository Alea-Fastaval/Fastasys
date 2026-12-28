using Fastasys.ApiService.Modules.Wear.Contracts;

namespace Fastasys.ApiService.Modules.Wear.Catalog;

// A row of the previous system's "Rediger wear egenskaber" (wear/attributes): Dansk and Engelsk
public abstract record WearAttributeFieldsDto
{
    public string? NameDanish { get; init; }
    public string? NameEnglish { get; init; }
}

// "Tilføj egenskab" under one of the kinds
public record CreateWearAttributeDto : WearAttributeFieldsDto
{
    public WearAttributeKind? Kind { get; init; }
}

// "Gem" on a changed row
public record UpdateWearAttributeDto : WearAttributeFieldsDto;

public interface IWearAttributes
{
    Task<IReadOnlyList<WearAttributeDto>> GetAll();
    Task<WearCatalogResult<WearAttributeDto>> Create(CreateWearAttributeDto dto);
    Task<WearCatalogResult<WearAttributeDto>> Update(int id, UpdateWearAttributeDto dto);
}
