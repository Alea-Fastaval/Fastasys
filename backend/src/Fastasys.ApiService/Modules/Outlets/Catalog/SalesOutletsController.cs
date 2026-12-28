using Fastasys.ApiService.Modules.Outlets.Contracts;
using Fastasys.ApiService.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.Outlets;

[ApiController]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/sales-outlets")]
public partial class SalesOutletsController(FastasysDbContext db, IOutletOperations operations) : ControllerBase
{
    private readonly FastasysDbContext _db = db;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<SalesOutletDto>>> List(CancellationToken ct)
    {
        if (await CurrentActor(ct) is not { } actor) return Forbid();
        return Map(await operations.ListAsync(actor, ct));
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<SalesOutletDto>> Get(int id, CancellationToken ct)
    {
        if (await CurrentActor(ct) is not { } actor) return Forbid();
        return Map(await operations.GetAsync(actor, id, ct));
    }

    [HttpPost]
    public async Task<ActionResult<SalesOutletDto>> Create(SalesOutletValues dto, CancellationToken ct)
    {
        if (await CurrentActor(ct) is not { } actor) return Forbid();
        var result = await operations.CreateAsync(actor, dto, ct);
        return result.Value is { } outlet ? CreatedAtAction(nameof(Get), new { id = outlet.Id }, outlet) : Map(result);
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<SalesOutletDto>> Update(int id, SalesOutletValues dto, CancellationToken ct)
    {
        if (await CurrentActor(ct) is not { } actor) return Forbid();
        return Map(await operations.UpdateAsync(actor, id, dto, ct));
    }
}
