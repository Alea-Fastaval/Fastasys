using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Controllers;

public record SalesOutletDto(int Id, string Name, string Description, bool IsActive, bool CanManageProducts, bool CanManageMembers);

public record SalesOutletValues(
    [Required, StringLength(160)] string Name,
    [StringLength(4000)] string? Description,
    bool? IsActive = null
);

public record SalesOutletMemberDto(int UserId, string Username, string DisplayName, string Role);

public record SalesOutletCandidateDto(int UserId, string Username, string DisplayName);

public record SalesOutletMemberValues([Required] string Role);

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

[ApiController]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/sales-outlets")]
public class SalesOutletsController(FastasysDbContext db, ILogger<SalesOutletsController> logger) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<SalesOutletDto>>> List(CancellationToken ct)
    {
        if (await CurrentActor(ct) is not { } actor) return Forbid();
        if (!actor.IsAdmin && !actor.HasModuleGrant && !await VisibleOutlets(actor).AnyAsync(ct)) return Forbid();
        return Ok(await ProjectOutlets(VisibleOutlets(actor).OrderBy(outlet => outlet.Name).ThenBy(outlet => outlet.Id), actor).ToListAsync(ct));
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<SalesOutletDto>> Get(int id, CancellationToken ct)
    {
        if (await CurrentActor(ct) is not { } actor) return Forbid();
        var outlet = await ProjectOutlets(VisibleOutlets(actor).Where(outlet => outlet.Id == id), actor).SingleOrDefaultAsync(ct);
        return outlet is null ? NotFound() : Ok(outlet);
    }

    [HttpPost]
    public async Task<ActionResult<SalesOutletDto>> Create(SalesOutletValues dto, CancellationToken ct)
    {
        if (await CurrentActor(ct) is not { IsAdmin: true } actor) return Forbid();
        if (HasInvalidText(dto.Name, dto.Description)) return BadRequest(new { code = "invalid_text" });
        var outlet = new SalesOutlet();
        SetOutletValues(outlet, dto);
        db.SalesOutlets.Add(outlet);
        if (!await SaveUnique(ct)) return Conflict(new { code = "duplicate_outlet_name" });
        logger.LogInformation("Sales outlet {OutletId} created by user {UserId}", outlet.Id, actor.Id);
        return CreatedAtAction(nameof(Get), new { id = outlet.Id }, ToAdminDto(outlet));
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<SalesOutletDto>> Update(int id, SalesOutletValues dto, CancellationToken ct)
    {
        if (await CurrentActor(ct) is not { IsAdmin: true } actor) return Forbid();
        if (HasInvalidText(dto.Name, dto.Description)) return BadRequest(new { code = "invalid_text" });
        var outlet = await db.SalesOutlets.SingleOrDefaultAsync(outlet => outlet.Id == id, ct);
        if (outlet is null) return NotFound();
        SetOutletValues(outlet, dto);
        if (!await SaveUnique(ct)) return Conflict(new { code = "duplicate_outlet_name" });
        logger.LogInformation("Sales outlet {OutletId} updated by user {UserId}", outlet.Id, actor.Id);
        return Ok(ToAdminDto(outlet));
    }

    [HttpGet("{id:int}/members")]
    public async Task<ActionResult<IReadOnlyList<SalesOutletMemberDto>>> Members(int id, CancellationToken ct)
    {
        if (await CurrentActor(ct) is not { IsAdmin: true }) return Forbid();
        if (!await OutletExists(id, ct)) return NotFound();
        var members = await db.SalesOutletMembers.AsNoTracking().Where(link => link.OutletId == id)
            .Select(link => new { link.UserId, link.User.Username, link.User.FirstName, link.User.LastName, link.Role })
            .OrderBy(link => link.Username).ToListAsync(ct);
        return Ok(members.Select(link => new SalesOutletMemberDto(link.UserId, link.Username,
            DisplayName(link.Username, link.FirstName, link.LastName), link.Role.ToString())).ToList());
    }

    [HttpGet("{id:int}/member-candidates")]
    public async Task<ActionResult<IReadOnlyList<SalesOutletCandidateDto>>> MemberCandidates(int id, CancellationToken ct)
    {
        if (await CurrentActor(ct) is not { IsAdmin: true }) return Forbid();
        if (!await OutletExists(id, ct)) return NotFound();
        var users = await db.Users.AsNoTracking().Where(user => user.IsActive
                && !db.SalesOutletMembers.Any(link => link.OutletId == id && link.UserId == user.Id))
            .OrderBy(user => user.Username)
            .Select(user => new { user.Id, user.Username, user.FirstName, user.LastName }).ToListAsync(ct);
        return Ok(users.Select(user => new SalesOutletCandidateDto(user.Id, user.Username,
            DisplayName(user.Username, user.FirstName, user.LastName))).ToList());
    }

    [HttpPut("{id:int}/members/{userId:int}")]
    public async Task<ActionResult<SalesOutletMemberDto>> SetMember(int id, int userId, SalesOutletMemberValues dto, CancellationToken ct)
    {
        if (await CurrentActor(ct) is not { IsAdmin: true } actor) return Forbid();
        if (!await OutletExists(id, ct)) return NotFound();
        var role = dto.Role switch
        {
            nameof(SalesOutletRole.Viewer) => (SalesOutletRole?)SalesOutletRole.Viewer,
            nameof(SalesOutletRole.Manager) => SalesOutletRole.Manager,
            _ => null,
        };
        if (role is null) return BadRequest(new { code = "invalid_outlet_role" });
        var user = await db.Users.AsNoTracking().Where(user => user.Id == userId && user.IsActive)
            .Select(user => new { user.Username, user.FirstName, user.LastName }).SingleOrDefaultAsync(ct);
        if (user is null) return NotFound();

        var link = await db.SalesOutletMembers.SingleOrDefaultAsync(link => link.OutletId == id && link.UserId == userId, ct);
        if (link is null)
        {
            link = new SalesOutletMember { OutletId = id, UserId = userId };
            db.SalesOutletMembers.Add(link);
        }
        link.Role = role.Value;
        if (!await SaveUnique(ct)) return Conflict(new { code = "outlet_membership_changed" });
        logger.LogInformation("Sales outlet {OutletId} member {MemberId} role set to {Role} by {UserId}",
            id, userId, role.Value, actor.Id);
        return Ok(new SalesOutletMemberDto(userId, user.Username, DisplayName(user.Username, user.FirstName, user.LastName), dto.Role));
    }

    [HttpDelete("{id:int}/members/{userId:int}")]
    public async Task<IActionResult> RemoveMember(int id, int userId, CancellationToken ct)
    {
        if (await CurrentActor(ct) is not { IsAdmin: true } actor) return Forbid();
        if (!await OutletExists(id, ct)) return NotFound();
        var link = await db.SalesOutletMembers.SingleOrDefaultAsync(link => link.OutletId == id && link.UserId == userId, ct);
        if (link is null) return NoContent();
        db.SalesOutletMembers.Remove(link);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Sales outlet {OutletId} member {MemberId} removed by {UserId}", id, userId, actor.Id);
        return NoContent();
    }

    [HttpGet("{id:int}/products")]
    public async Task<ActionResult<IReadOnlyList<SalesOutletProductDto>>> Products(int id, [FromQuery] bool includeArchived, CancellationToken ct)
    {
        if (await CurrentActor(ct) is not { } actor) return Forbid();
        var outlet = await ProjectOutlets(VisibleOutlets(actor).Where(outlet => outlet.Id == id), actor).SingleOrDefaultAsync(ct);
        if (outlet is null) return NotFound();
        if (includeArchived && !outlet.CanManageProducts && !actor.IsAdmin) return Forbid();

        return Ok(await db.Products.AsNoTracking().Where(item => item.OutletId == id && (includeArchived || item.IsActive))
            .OrderBy(item => item.Name).ThenBy(item => item.Id)
            .Select(item => new SalesOutletProductDto(item.Id, item.OutletId, item.Name, item.Description, item.Price,
                item.Stock, item.Category, item.IsActive, item.Sku)).ToListAsync(ct));
    }

    [HttpPost("{id:int}/products")]
    public async Task<ActionResult<SalesOutletProductDto>> CreateProduct(int id, CreateSalesOutletProduct dto, CancellationToken ct)
    {
        var access = await ProductWriter(id, ct);
        if (access.Error is not null) return access.Error;
        if (HasInvalidText(dto.Name, dto.Description, dto.Category, dto.Sku)) return BadRequest(new { code = "invalid_text" });
        if (decimal.Round(dto.Price, 2) != dto.Price) return BadRequest(new { code = "invalid_price_precision" });
        var product = new Product { OutletId = id, Stock = dto.Stock };
        SetProductValues(product, dto.Name, dto.Description, dto.Price, dto.Category, dto.Sku);
        db.Products.Add(product);
        if (!await SaveUnique(ct)) return Conflict(new { code = "duplicate_sku" });
        logger.LogInformation("Sales outlet {OutletId} product {ProductId} created by {UserId}", id, product.Id, access.UserId);
        return StatusCode(StatusCodes.Status201Created, ToProductDto(product));
    }

    [HttpPut("{id:int}/products/{productId:int}")]
    public async Task<ActionResult<SalesOutletProductDto>> UpdateProduct(int id, int productId, UpdateSalesOutletProduct dto, CancellationToken ct)
    {
        var access = await ProductWriter(id, ct);
        if (access.Error is not null) return access.Error;
        if (HasInvalidText(dto.Name, dto.Description, dto.Category, dto.Sku)) return BadRequest(new { code = "invalid_text" });
        if (decimal.Round(dto.Price, 2) != dto.Price) return BadRequest(new { code = "invalid_price_precision" });
        var product = await ScopedProduct(id, productId, ct);
        if (product is null) return NotFound();
        SetProductValues(product, dto.Name, dto.Description, dto.Price, dto.Category, dto.Sku);
        product.IsActive = dto.IsActive ?? product.IsActive;
        if (!await SaveUnique(ct)) return Conflict(new { code = "duplicate_sku" });
        logger.LogInformation("Sales outlet {OutletId} product {ProductId} updated by {UserId}", id, product.Id, access.UserId);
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
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Sales outlet {OutletId} product {ProductId} archived by {UserId}", id, product.Id, access.UserId);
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

    private IQueryable<SalesOutlet> VisibleOutlets(Actor actor) =>
        db.SalesOutlets.AsNoTracking()
            .Where(outlet => actor.IsAdmin || (outlet.IsActive && outlet.Members.Any(link => link.UserId == actor.Id)));

    private static IQueryable<SalesOutletDto> ProjectOutlets(IQueryable<SalesOutlet> outlets, Actor actor) =>
        outlets.Select(outlet => new SalesOutletDto(outlet.Id, outlet.Name, outlet.Description, outlet.IsActive,
            outlet.IsActive && (actor.IsAdmin || outlet.Members.Any(link =>
                link.UserId == actor.Id && link.Role == SalesOutletRole.Manager)),
            actor.IsAdmin));

    private Task<bool> OutletExists(int id, CancellationToken ct) => db.SalesOutlets.AnyAsync(outlet => outlet.Id == id, ct);

    private Task<Product?> ScopedProduct(int outletId, int productId, CancellationToken ct) =>
        db.Products.SingleOrDefaultAsync(product => product.Id == productId && product.OutletId == outletId, ct);

    private sealed record Actor(int Id, bool IsAdmin, bool HasModuleGrant);

    private Task<Actor?> CurrentActor(CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return Task.FromResult<Actor?>(null);
        // Membership and administrator state are checked in the database on every request.
        // Changes take effect independently of the lifetime of the user's existing token.
        return db.Users.AsNoTracking().Where(user => user.Id == id && user.IsActive)
            .Select(user => new Actor(
                user.Id,
                user.UserRoles.Any(link => link.Role.Name == RequireActiveAdminFilter.Role),
                user.UserRoles.SelectMany(link => link.Role.RolePrivileges).Any(grant =>
                    grant.Privilege.Key == EffectivePrivileges.SalesOutletView ||
                    grant.Privilege.Key == EffectivePrivileges.SalesOutletEdit)
            )).SingleOrDefaultAsync(ct);
    }

    private async Task<bool> SaveUnique(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return false;
        }
    }

    private static void SetOutletValues(SalesOutlet outlet, SalesOutletValues dto)
    {
        outlet.Name = dto.Name.Trim();
        outlet.NormalizedName = outlet.Name.ToUpperInvariant();
        outlet.Description = dto.Description?.Trim() ?? string.Empty;
        outlet.IsActive = dto.IsActive ?? outlet.IsActive;
    }

    private static void SetProductValues(Product product, string name, string? description, decimal price, string? category, string? sku)
    {
        product.Name = name.Trim();
        product.Description = description?.Trim() ?? string.Empty;
        product.Price = price;
        product.Category = category?.Trim() ?? string.Empty;
        product.Sku = string.IsNullOrWhiteSpace(sku) ? null : sku.Trim().ToUpperInvariant();
    }

    private static SalesOutletDto ToAdminDto(SalesOutlet outlet) =>
        new(outlet.Id, outlet.Name, outlet.Description, outlet.IsActive, outlet.IsActive, true);

    private static SalesOutletProductDto ToProductDto(Product product) =>
        new(product.Id, product.OutletId, product.Name, product.Description, product.Price, product.Stock,
            product.Category, product.IsActive, product.Sku);

    private static string DisplayName(string username, string firstName, string lastName) =>
        ($"{firstName} {lastName}".Trim()) is { Length: > 0 } name ? name : username;

    private static bool HasInvalidText(params string?[] values) => values.Any(value => value?.Contains('\0') == true);
}
