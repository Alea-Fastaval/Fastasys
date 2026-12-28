using Fastasys.ApiService.Modules.Outlets;
using Fastasys.ApiService.Modules.Outlets.Contracts;
using Fastasys.ApiService.Modules.Outlets.Domain;
using Fastasys.Modules.Outlets.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Fastasys.Modules.Outlets;

internal sealed partial class OutletOperations
{
    public async Task<OutletResult<IReadOnlyList<SalesOutletProductDto>>> ProductsAsync(OutletActor actor, int id, bool includeArchived, CancellationToken ct)
    {
        var outlet = await ProjectOutlets(VisibleOutlets(actor).Where(outlet => outlet.Id == id), actor).SingleOrDefaultAsync(ct);
        if (outlet is null) return new(OutletStatus.NotFound);
        if (includeArchived && !outlet.CanManageProducts && !actor.IsAdmin) return new(OutletStatus.Forbidden);

        return new(OutletStatus.Ok, await _db.Products.AsNoTracking().Where(item => item.OutletId == id && (includeArchived || item.IsActive))
            .OrderBy(item => item.Name).ThenBy(item => item.Id)
            .Select(item => new SalesOutletProductDto(item.Id, item.OutletId, item.Name, item.Description, item.Price,
                item.Stock, item.Category, item.IsActive, item.Sku)).ToListAsync(ct));
    }

    public async Task<OutletResult<SalesOutletProductDto>> CreateProductAsync(OutletActor actor, int id, CreateSalesOutletProduct dto, CancellationToken ct)
    {
        var access = await ProductWriter(actor, id, ct);
        if (access.Status != OutletStatus.Ok) return new(access.Status, Code: access.Code);
        if (OutletRules.HasInvalidText(dto.Name, dto.Description, dto.Category, dto.Sku)) return new(OutletStatus.Invalid, Code: "invalid_text");
        if (!OutletRules.HasValidPricePrecision(dto.Price)) return new(OutletStatus.Invalid, Code: "invalid_price_precision");
        var product = new Product { OutletId = id, Stock = dto.Stock };
        SetProductValues(product, dto.Name, dto.Description, dto.Price, dto.Category, dto.Sku);
        _db.Products.Add(product);
        if (!await SaveUnique(ct)) return new(OutletStatus.Conflict, Code: "duplicate_sku");
        _logger.LogInformation("Sales outlet {OutletId} product {ProductId} created by {UserId}", id, product.Id, actor.Id);
        return new(OutletStatus.Ok, ToProductDto(product));
    }

    public async Task<OutletResult<SalesOutletProductDto>> UpdateProductAsync(OutletActor actor, int id, int productId, UpdateSalesOutletProduct dto, CancellationToken ct)
    {
        var access = await ProductWriter(actor, id, ct);
        if (access.Status != OutletStatus.Ok) return new(access.Status, Code: access.Code);
        if (OutletRules.HasInvalidText(dto.Name, dto.Description, dto.Category, dto.Sku)) return new(OutletStatus.Invalid, Code: "invalid_text");
        if (!OutletRules.HasValidPricePrecision(dto.Price)) return new(OutletStatus.Invalid, Code: "invalid_price_precision");
        var product = await ScopedProduct(id, productId, ct);
        if (product is null) return new(OutletStatus.NotFound);
        SetProductValues(product, dto.Name, dto.Description, dto.Price, dto.Category, dto.Sku);
        product.IsActive = dto.IsActive ?? product.IsActive;
        if (!await SaveUnique(ct)) return new(OutletStatus.Conflict, Code: "duplicate_sku");
        _logger.LogInformation("Sales outlet {OutletId} product {ProductId} updated by {UserId}", id, product.Id, actor.Id);
        return new(OutletStatus.Ok, ToProductDto(product));
    }

    public async Task<OutletResult<object>> ArchiveProductAsync(OutletActor actor, int id, int productId, CancellationToken ct)
    {
        var access = await ProductWriter(actor, id, ct);
        if (access.Status != OutletStatus.Ok) return new(access.Status, Code: access.Code);
        var product = await ScopedProduct(id, productId, ct);
        if (product is null) return new(OutletStatus.NotFound);
        if (!product.IsActive) return new(OutletStatus.NoContent);

        product.IsActive = false;
        await _db.SaveChangesAsync(ct);
        _logger.LogInformation("Sales outlet {OutletId} product {ProductId} archived by {UserId}", id, product.Id, actor.Id);
        return new(OutletStatus.NoContent);
    }

    private async Task<(OutletStatus Status, string? Code)> ProductWriter(OutletActor actor, int id, CancellationToken ct)
    {
        var outlet = await ProjectOutlets(VisibleOutlets(actor).Where(outlet => outlet.Id == id), actor).SingleOrDefaultAsync(ct);
        if (outlet is null) return (OutletStatus.NotFound, null);
        if (!outlet.IsActive) return (OutletStatus.Conflict, "outlet_archived");
        return outlet.CanManageProducts ? (OutletStatus.Ok, null) : (OutletStatus.Forbidden, null);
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
