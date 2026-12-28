using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Modules.Tickets.Catalog;

[ApiController]
[Route("api/ticket-types")]
[Authorize(Policy = "TicketTypeView")]
public class TicketTypesController(FastasysDbContext db, IOptions<ConventionOptions> convention,
    ILogger<TicketTypesController> logger, ITicketCatalogOperations catalog) : ControllerBase
{
    private CancellationToken Ct => HttpContext?.RequestAborted ?? default;

    [HttpGet]
    public async Task<ActionResult<IEnumerable<TicketTypeDto>>> GetAll() => Ok(await catalog.GetAllAsync(Ct));

    [HttpGet("{id:int}")]
    public async Task<ActionResult<TicketTypeDto>> Get(int id) => Result(await catalog.GetAsync(id, Ct));

    [HttpGet("stats")]
    public async Task<ActionResult<IEnumerable<TicketStatsGroupDto>>> GetStats() => Ok(await catalog.GetStatsAsync(Ct));

    [HttpPost]
    [Authorize(Policy = "TicketTypeManagement")]
    public async Task<ActionResult<TicketTypeDto>> Create([FromBody] CreateTicketTypeDto dto)
    {
        var dates = await ConventionOptions.ReadEffectiveAsync(db, convention.Value, Ct);
        var result = await catalog.CreateAsync(dto, dates.Start, dates.End, Ct);
        if (result.Status != TicketCatalogStatus.Created) return Result(result);
        logger.LogInformation("Ticket type {TicketTypeId} created by user {UserId}", result.Value!.Id, CurrentUserId());
        return CreatedAtAction(nameof(Get), new { id = result.Value.Id }, result.Value);
    }

    [HttpPut("{id:int}")]
    [Authorize(Policy = "TicketTypeManagement")]
    public async Task<ActionResult<TicketTypeDto>> Update(int id, [FromBody] UpdateTicketTypeDto dto)
    {
        var dates = await ConventionOptions.ReadEffectiveAsync(db, convention.Value, Ct);
        var result = await catalog.UpdateAsync(id, dto, dates.Start, dates.End, Ct);
        if (result.Status == TicketCatalogStatus.Ok)
            logger.LogInformation("Ticket type {TicketTypeId} updated by user {UserId}", id, CurrentUserId());
        return Result(result);
    }

    [HttpDelete("{id:int}")]
    [Authorize(Policy = "TicketTypeManagement")]
    public async Task<IActionResult> Delete(int id)
    {
        var result = await catalog.DeleteAsync(id, Ct);
        if (result.Status != TicketCatalogStatus.Deleted) return Result(result);
        logger.LogInformation("Ticket type {TicketTypeId} deleted by user {UserId}", id, CurrentUserId());
        return Ok(new { message = "Ticket type deleted successfully" });
    }

    private ActionResult Result(TicketCatalogResult result) => result.Status switch
    {
        TicketCatalogStatus.Ok => Ok(result.Value),
        TicketCatalogStatus.Missing => NotFound(result.Error),
        TicketCatalogStatus.Invalid => BadRequest(result.Error),
        _ => Conflict(result.Error),
    };

    private string? CurrentUserId() => User?.FindFirstValue(ClaimTypes.NameIdentifier);
}
