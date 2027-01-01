using Fastasys.ApiService.Conventions;
using Fastasys.ApiService.Modules.Food.Orders;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.Food.Catalog;

[ApiController]
[Authorize]
[Route("api/food")]
public class FoodController(IFoodAdministration catalog, IServingOrderOperations orders) : ControllerBase
{
    [Authorize(Policy = "FoodServingView")]
    [HttpGet("types")]
    public Task<List<FoodTypeView>> GetTypes(CancellationToken ct) => catalog.GetTypes(ct);

    [HttpPost("types")]
    [Authorize(Policy = "FoodManagement")]
    public async Task<ActionResult<FoodTypeView>> CreateType(FoodTypeRequest request, CancellationToken ct) => Result(await catalog.CreateType(request, ct));

    [HttpPut("types/{id:int}")]
    [Authorize(Policy = "FoodManagement")]
    public async Task<ActionResult<FoodTypeView>> UpdateType(int id, FoodTypeRequest request, CancellationToken ct)
    {
        var result = await catalog.UpdateType(id, request, ct);
        return result.Status == FoodCatalogStatus.Ok ? result.Value! : Result(result);
    }

    [HttpDelete("types/{id:int}")]
    [Authorize(Policy = "FoodManagement")]
    public async Task<IActionResult> DeleteType(int id, CancellationToken ct) => Result(await catalog.DeleteType(id, ct));

    [HttpGet("servings")]
    [Authorize(Policy = "FoodServingView")]
    public Task<IReadOnlyList<FoodServingDto>> GetServings(CancellationToken ct) => catalog.GetServings(Now(), ct);

    [HttpPost("servings")]
    [Authorize(Policy = "FoodManagement")]
    public async Task<ActionResult<FoodServingDto>> CreateServing(FoodServingRequest request, CancellationToken ct) => Result(await catalog.CreateServing(request, Now(), ct));

    [HttpPut("servings/{id:int}")]
    [Authorize(Policy = "FoodManagement")]
    public async Task<ActionResult<FoodServingDto>> UpdateServing(int id, ServingTimesRequest request, CancellationToken ct)
    {
        var result = await catalog.UpdateServing(id, request, Now(), ct);
        return result.Status == FoodCatalogStatus.Ok ? result.Value! : Result(result);
    }

    [HttpDelete("servings/{id:int}")]
    [Authorize(Policy = "FoodManagement")]
    public async Task<IActionResult> DeleteServing(int id, CancellationToken ct) => Result(await catalog.DeleteServing(id, ct));

    [HttpGet("servings/counts")]
    [Authorize(Policy = "FoodServingView")]
    public Task<List<DatedFoodCount>> GetAllCounts(CancellationToken ct) => catalog.GetAllCounts(ct);

    [HttpGet("servings/{id:int}/counts")]
    [Authorize(Policy = "FoodServingView")]
    public async Task<ActionResult<IReadOnlyList<FoodServingCount>>> GetCounts(int id, CancellationToken ct) => Result(await catalog.GetCounts(id, ct));

    private ActionResult Result<T>(FoodCatalogResult<T> result) => result.Status switch
    {
        FoodCatalogStatus.Ok => Ok(result.Value),
        FoodCatalogStatus.Created => StatusCode(StatusCodes.Status201Created, result.Value),
        FoodCatalogStatus.NoContent => NoContent(),
        FoodCatalogStatus.Invalid => BadRequest(new { code = result.Code }),
        FoodCatalogStatus.Missing => NotFound(new { code = result.Code }),
        _ => Conflict(new { code = result.Code }),
    };

    private static DateTime Now() => ConventionTime.LocalFromUtc(DateTime.UtcNow);

    [HttpPut("servings/{id:int}/order")]
    [Authorize(Policy = "FoodOrdering")]
    public async Task<IActionResult> SetOrder(int id, SetFoodOrderDto request, CancellationToken ct) =>
        OrderResult(await orders.SetOrder(id, request, ct));

    [HttpPost("order")]
    [Authorize(Policy = "FoodOrdering")]
    public async Task<IActionResult> OrderFood(OrderFoodDto request, CancellationToken ct) =>
        OrderResult(await orders.OrderFood(request, ct));

    private IActionResult OrderResult(ServingOrderResult result) => result.Outcome switch
    {
        ServingOrderOutcome.Created => Ok(new { message = "Food ordered successfully" }),
        ServingOrderOutcome.NoContent => NoContent(),
        ServingOrderOutcome.Invalid => BadRequest(new { code = result.Code }),
        ServingOrderOutcome.Missing => NotFound(new { code = result.Code }),
        _ => Conflict(new { code = result.Code }),
    };
}
