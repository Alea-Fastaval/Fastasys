using Fastasys.ApiService.Modules.Outlets.Domain;
using System.ComponentModel.DataAnnotations;
using Fastasys.ApiService.Data.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Outlets;

public record SalesOutletProductDto(
    int Id, int OutletId, string Name, string Description, decimal Price, int? Stock, string Category, bool IsActive, string? Sku
);

public record CreateSalesOutletProduct(
    [Required, StringLength(160)] string Name,
    [StringLength(4000)] string? Description,
    [Range(typeof(decimal), "0", "1000000000")] decimal Price,
    [StringLength(160)] string? Category,
    [Range(0, int.MaxValue)] int? Stock = null,
    [StringLength(64)] string? Sku = null
);

public record UpdateSalesOutletProduct(
    [Required, StringLength(160)] string Name,
    [StringLength(4000)] string? Description,
    [Range(typeof(decimal), "0", "1000000000")] decimal Price,
    [StringLength(160)] string? Category,
    bool? IsActive = null,
    [StringLength(64)] string? Sku = null
);

public partial class SalesOutletsController
{
    [HttpGet("{id:int}/products")]
    public async Task<ActionResult<IReadOnlyList<SalesOutletProductDto>>> Products(int id, [FromQuery] bool includeArchived, CancellationToken ct)
    {
        if (await CurrentActor(ct) is not { } actor) return Forbid();
        var outlet = await ProjectOutlets(VisibleOutlets(actor).Where(outlet => outlet.Id == id), actor).SingleOrDefaultAsync(ct);
        if (outlet is null) return NotFound();
        if (includeArchived && !outlet.CanManageProducts && !actor.IsAdmin) return Forbid();

        return Ok(await _db.Products.AsNoTracking().Where(item => item.OutletId == id && (includeArchived || item.IsActive))
            .OrderBy(item => item.Name).ThenBy(item => item.Id)
            .Select(item => new SalesOutletProductDto(item.Id, item.OutletId, item.Name, item.Description, item.Price,
                item.Stock, item.Category, item.IsActive, item.Sku)).ToListAsync(ct));
    }

    [HttpPost("{id:int}/products")]
    public async Task<ActionResult<SalesOutletProductDto>> CreateProduct(int id, CreateSalesOutletProduct dto, CancellationToken ct)
    {
        var access = await ProductWriter(id, ct);
        if (access.Error is not null) return access.Error;
        if (OutletRules.HasInvalidText(dto.Name, dto.Description, dto.Category, dto.Sku)) return BadRequest(new { code = "invalid_text" });
        if (!OutletRules.HasValidPricePrecision(dto.Price)) return BadRequest(new { code = "invalid_price_precision" });
        var product = new Product { OutletId = id, Stock = dto.Stock };
        SetProductValues(product, dto.Name, dto.Description, dto.Price, dto.Category, dto.Sku);
        _db.Products.Add(product);
        if (!await SaveUnique(ct)) return Conflict(new { code = "duplicate_sku" });
        _logger.LogInformation("Sales outlet {OutletId} product {ProductId} created by {UserId}", id, product.Id, access.UserId);
        return StatusCode(StatusCodes.Status201Created, ToProductDto(product));
    }

    [HttpPut("{id:int}/products/{productId:int}")]
    public async Task<ActionResult<SalesOutletProductDto>> UpdateProduct(int id, int productId, UpdateSalesOutletProduct dto, CancellationToken ct)
    {
        var access = await ProductWriter(id, ct);
        if (access.Error is not null) return access.Error;
        if (OutletRules.HasInvalidText(dto.Name, dto.Description, dto.Category, dto.Sku)) return BadRequest(new { code = "invalid_text" });
        if (!OutletRules.HasValidPricePrecision(dto.Price)) return BadRequest(new { code = "invalid_price_precision" });
        var product = await ScopedProduct(id, productId, ct);
        if (product is null) return NotFound();
        SetProductValues(product, dto.Name, dto.Description, dto.Price, dto.Category, dto.Sku);
        product.IsActive = dto.IsActive ?? product.IsActive;
        if (!await SaveUnique(ct)) return Conflict(new { code = "duplicate_sku" });
        _logger.LogInformation("Sales outlet {OutletId} product {ProductId} updated by {UserId}", id, product.Id, access.UserId);
        return Ok(ToProductDto(product));
    }

    [HttpDelete("{id:int}/products/{productId:int}")]
    public async Task<IActionResult> ArchiveProduct(int id, int productId, CancellationToken ct)
    {
        var access = await ProductWriter(id, ct);
        if (access.Error is not null) return access.Error;
        var product = await ScopedProduct(id, productId, ct);
        if (product is null) return NotFound();
        if (!product.IsActive) return NoContent();

        product.IsActive = false;
        await _db.SaveChangesAsync(ct);
        _logger.LogInformation("Sales outlet {OutletId} product {ProductId} archived by {UserId}", id, product.Id, access.UserId);
        return NoContent();
    }

    private async Task<(int UserId, ActionResult? Error)> ProductWriter(int id, CancellationToken ct)
    {
        if (await CurrentActor(ct) is not { } actor) return (0, Forbid());
        var outlet = await ProjectOutlets(VisibleOutlets(actor).Where(outlet => outlet.Id == id), actor).SingleOrDefaultAsync(ct);
        if (outlet is null) return (0, NotFound());
        if (!outlet.IsActive) return (0, Conflict(new { code = "outlet_archived" }));
        return outlet.CanManageProducts ? (actor.Id, null) : (0, Forbid());
    }

    private static void SetProductValues(Product product, string name, string? description, decimal price, string? category, string? sku)
    {
        product.Name = name.Trim();
        product.Description = description?.Trim() ?? string.Empty;
        product.Price = price;
        product.Category = category?.Trim() ?? string.Empty;
        product.Sku = OutletRules.NormalizeSku(sku);
    }

    private static SalesOutletProductDto ToProductDto(Product product) =>
        new(product.Id, product.OutletId, product.Name, product.Description, product.Price, product.Stock,
            product.Category, product.IsActive, product.Sku);
}
