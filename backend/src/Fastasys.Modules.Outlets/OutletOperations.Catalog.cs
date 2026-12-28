using Fastasys.ApiService.Modules.Outlets;
using Fastasys.ApiService.Modules.Outlets.Contracts;
using Fastasys.ApiService.Modules.Outlets.Domain;
using Fastasys.Modules.Outlets.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Fastasys.Modules.Outlets;

internal sealed partial class OutletOperations(OutletsDbContext db, IOutletUsers users, ILogger<OutletOperations> logger) : IOutletOperations
{
    private readonly OutletsDbContext _db = db;
    private readonly ILogger<OutletOperations> _logger = logger;

    public async Task<OutletResult<IReadOnlyList<SalesOutletDto>>> ListAsync(OutletActor actor, CancellationToken ct)
    {
        if (!actor.IsAdmin && !actor.HasModuleGrant && !await VisibleOutlets(actor).AnyAsync(ct)) return new(OutletStatus.Forbidden);
        return new(OutletStatus.Ok, await ProjectOutlets(VisibleOutlets(actor).OrderBy(outlet => outlet.Name).ThenBy(outlet => outlet.Id), actor).ToListAsync(ct));
    }

    public async Task<OutletResult<SalesOutletDto>> GetAsync(OutletActor actor, int id, CancellationToken ct)
    {
        var outlet = await ProjectOutlets(VisibleOutlets(actor).Where(outlet => outlet.Id == id), actor).SingleOrDefaultAsync(ct);
        return outlet is null ? new(OutletStatus.NotFound) : new(OutletStatus.Ok, outlet);
    }

    public async Task<OutletResult<SalesOutletDto>> CreateAsync(OutletActor actor, SalesOutletValues dto, CancellationToken ct)
    {
        if (!actor.IsAdmin) return new(OutletStatus.Forbidden);
        if (OutletRules.HasInvalidText(dto.Name, dto.Description)) return new(OutletStatus.Invalid, Code: "invalid_text");
        var outlet = new SalesOutlet();
        SetOutletValues(outlet, dto);
        _db.SalesOutlets.Add(outlet);
        if (!await SaveUnique(ct)) return new(OutletStatus.Conflict, Code: "duplicate_outlet_name");
        _logger.LogInformation("Sales outlet {OutletId} created by user {UserId}", outlet.Id, actor.Id);
        return new(OutletStatus.Ok, ToAdminDto(outlet));
    }

    public async Task<OutletResult<SalesOutletDto>> UpdateAsync(OutletActor actor, int id, SalesOutletValues dto, CancellationToken ct)
    {
        if (!actor.IsAdmin) return new(OutletStatus.Forbidden);
        if (OutletRules.HasInvalidText(dto.Name, dto.Description)) return new(OutletStatus.Invalid, Code: "invalid_text");
        var outlet = await _db.SalesOutlets.SingleOrDefaultAsync(outlet => outlet.Id == id, ct);
        if (outlet is null) return new(OutletStatus.NotFound);
        SetOutletValues(outlet, dto);
        if (!await SaveUnique(ct)) return new(OutletStatus.Conflict, Code: "duplicate_outlet_name");
        _logger.LogInformation("Sales outlet {OutletId} updated by user {UserId}", outlet.Id, actor.Id);
        return new(OutletStatus.Ok, ToAdminDto(outlet));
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
