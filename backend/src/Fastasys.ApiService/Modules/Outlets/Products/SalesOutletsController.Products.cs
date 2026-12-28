using Fastasys.ApiService.Modules.Outlets.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.Outlets;

public partial class SalesOutletsController
{
    [HttpGet("{id:int}/products")]
    public async Task<ActionResult<IReadOnlyList<SalesOutletProductDto>>> Products(int id, [FromQuery] bool includeArchived, CancellationToken ct)
    {
        if (await CurrentActor(ct) is not { } actor) return Forbid();
        return Map(await operations.ProductsAsync(actor, id, includeArchived, ct));
    }

    [HttpPost("{id:int}/products")]
    public async Task<ActionResult<SalesOutletProductDto>> CreateProduct(int id, CreateSalesOutletProduct dto, CancellationToken ct)
    {
        if (await CurrentActor(ct) is not { } actor) return Forbid();
        var result = await operations.CreateProductAsync(actor, id, dto, ct);
        return result.Value is { } product ? StatusCode(StatusCodes.Status201Created, product) : Map(result);
    }

    [HttpPut("{id:int}/products/{productId:int}")]
    public async Task<ActionResult<SalesOutletProductDto>> UpdateProduct(int id, int productId, UpdateSalesOutletProduct dto, CancellationToken ct)
    {
        if (await CurrentActor(ct) is not { } actor) return Forbid();
        return Map(await operations.UpdateProductAsync(actor, id, productId, dto, ct));
    }

    [HttpDelete("{id:int}/products/{productId:int}")]
    public async Task<IActionResult> ArchiveProduct(int id, int productId, CancellationToken ct)
    {
        if (await CurrentActor(ct) is not { } actor) return Forbid();
        return Map(await operations.ArchiveProductAsync(actor, id, productId, ct));
    }
}
