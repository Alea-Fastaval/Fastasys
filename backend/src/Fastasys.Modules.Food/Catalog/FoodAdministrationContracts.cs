using System.ComponentModel.DataAnnotations;
using Fastasys.ApiService.Modules.Food.Contracts;

namespace Fastasys.ApiService.Modules.Food.Catalog;

public record FoodTypeRequest([Required, MaxLength(256)] string Name, [Required, MaxLength(256)] string NameEnglish,
    [Required] decimal? Price, [Required] MealPeriod? MealPeriod, [Required] FoodDiet? Diet, [Required] int[] ServingIds,
    [MaxLength(2000)] string? DescriptionDanish = null, [MaxLength(2000)] string? DescriptionEnglish = null, bool? IsOfferedInSignup = null);

public record FoodServingRequest([Required] DateOnly? Date, [Required] MealPeriod? MealPeriod,
    [Required] TimeOnly? StartsAt, [Required] TimeOnly? EndsAt);

public record FoodServingDto(int Id, DateOnly Date, MealPeriod MealPeriod, TimeOnly StartsAt, TimeOnly EndsAt, int[] FoodTypeIds, bool IsCurrent);

public record FoodServingCount(int FoodTypeId, int Ordered, int HandedOut);
public record DatedFoodCount(DateTime Date, int FoodTypeId, int Ordered, int HandedOut);
public record ServingTimesRequest([Required] TimeOnly? StartsAt, [Required] TimeOnly? EndsAt);

public record OrderFoodDto(int ParticipantId, int FoodTypeId, DateTime Date, int Quantity = 1);

public record SetFoodOrderDto(int ParticipantId, int FoodTypeId, [Required, Range(0, int.MaxValue)] int? Quantity);

public record FoodTypeView(int Id, string Name, string NameEnglish, decimal Price, bool IsActive, MealPeriod? MealPeriod, FoodDiet? Diet,
    string DescriptionDanish = "", string DescriptionEnglish = "", bool IsOfferedInSignup = true)
{
    // The existing CRUD response never loads orders. Keep its JSON shape.
    public IReadOnlyList<object> ParticipantFoodOrders { get; } = [];
}

public enum FoodCatalogStatus { Ok, Created, NoContent, Invalid, Missing, Conflict }
public record FoodCatalogResult<T>(FoodCatalogStatus Status, T? Value = default, string? Code = null);

public interface IFoodAdministration
{
    Task<List<FoodTypeView>> GetTypes(CancellationToken ct);
    Task<FoodCatalogResult<FoodTypeView>> CreateType(FoodTypeRequest request, CancellationToken ct);
    Task<FoodCatalogResult<FoodTypeView>> UpdateType(int id, FoodTypeRequest request, CancellationToken ct);
    Task<FoodCatalogResult<object>> DeleteType(int id, CancellationToken ct);
    Task<IReadOnlyList<FoodServingDto>> GetServings(DateTime now, CancellationToken ct);
    Task<FoodCatalogResult<FoodServingDto>> CreateServing(FoodServingRequest request, DateTime now, CancellationToken ct);
    Task<FoodCatalogResult<FoodServingDto>> UpdateServing(int id, ServingTimesRequest request, DateTime now, CancellationToken ct);
    Task<FoodCatalogResult<object>> DeleteServing(int id, CancellationToken ct);
    Task<List<DatedFoodCount>> GetAllCounts(CancellationToken ct);
    Task<FoodCatalogResult<IReadOnlyList<FoodServingCount>>> GetCounts(int id, CancellationToken ct);
}
