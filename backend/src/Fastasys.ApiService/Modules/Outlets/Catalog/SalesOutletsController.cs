using Fastasys.ApiService.Modules.Outlets.Domain;
using System.ComponentModel.DataAnnotations;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Outlets;

public record SalesOutletDto(int Id, string Name, string Description, bool IsActive, bool CanManageProducts, bool CanManageMembers);

public record SalesOutletValues(
    [Required, StringLength(160)] string Name,
    [StringLength(4000)] string? Description,
    bool? IsActive = null
);

[ApiController]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/sales-outlets")]
public partial class SalesOutletsController(FastasysDbContext db, ILogger<SalesOutletsController> logger) : ControllerBase
{
    private readonly FastasysDbContext _db = db;
    private readonly ILogger<SalesOutletsController> _logger = logger;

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
        if (OutletRules.HasInvalidText(dto.Name, dto.Description)) return BadRequest(new { code = "invalid_text" });
        var outlet = new SalesOutlet();
        SetOutletValues(outlet, dto);
        _db.SalesOutlets.Add(outlet);
        if (!await SaveUnique(ct)) return Conflict(new { code = "duplicate_outlet_name" });
        _logger.LogInformation("Sales outlet {OutletId} created by user {UserId}", outlet.Id, actor.Id);
        return CreatedAtAction(nameof(Get), new { id = outlet.Id }, ToAdminDto(outlet));
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<SalesOutletDto>> Update(int id, SalesOutletValues dto, CancellationToken ct)
    {
        if (await CurrentActor(ct) is not { IsAdmin: true } actor) return Forbid();
        if (OutletRules.HasInvalidText(dto.Name, dto.Description)) return BadRequest(new { code = "invalid_text" });
        var outlet = await _db.SalesOutlets.SingleOrDefaultAsync(outlet => outlet.Id == id, ct);
        if (outlet is null) return NotFound();
        SetOutletValues(outlet, dto);
        if (!await SaveUnique(ct)) return Conflict(new { code = "duplicate_outlet_name" });
        _logger.LogInformation("Sales outlet {OutletId} updated by user {UserId}", outlet.Id, actor.Id);
        return Ok(ToAdminDto(outlet));
    }

    private static void SetOutletValues(SalesOutlet outlet, SalesOutletValues dto)
    {
        outlet.Name = dto.Name.Trim();
        outlet.NormalizedName = outlet.Name.ToUpperInvariant();
        outlet.Description = dto.Description?.Trim() ?? string.Empty;
        outlet.IsActive = dto.IsActive ?? outlet.IsActive;
    }

    private static SalesOutletDto ToAdminDto(SalesOutlet outlet) =>
        new(outlet.Id, outlet.Name, outlet.Description, outlet.IsActive, outlet.IsActive, true);
}
