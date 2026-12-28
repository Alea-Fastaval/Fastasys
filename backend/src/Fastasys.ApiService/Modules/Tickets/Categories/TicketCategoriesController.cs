using Fastasys.ApiService.Modules.Tickets.Catalog;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.Tickets.Categories;

[ApiController]
[Route("api/ticket-categories")]
[Authorize(Policy = "TicketTypeView")]
public class TicketCategoriesController(ITicketCategoryOperations categories) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<TicketCategoryDto>>> GetAll(CancellationToken ct) => Ok(await categories.GetAllAsync(ct));

    [HttpPost]
    [Authorize(Policy = "TicketTypeManagement")]
    public async Task<ActionResult<TicketCategoryDto>> Create(TicketCategoryFieldsDto dto, CancellationToken ct) => Result(await categories.CreateAsync(dto, ct));

    [HttpPut("{id:int}")]
    [Authorize(Policy = "TicketTypeManagement")]
    public async Task<ActionResult<TicketCategoryDto>> Update(int id, TicketCategoryFieldsDto dto, CancellationToken ct) => Result(await categories.UpdateAsync(id, dto, ct));

    [HttpPatch("{id:int}/archive")]
    [Authorize(Policy = "TicketTypeManagement")]
    public async Task<ActionResult<TicketCategoryDto>> Archive(int id, CancellationToken ct) => Result(await categories.ArchiveAsync(id, ct));

    [HttpDelete("{id:int}")]
    [Authorize(Policy = "TicketTypeManagement")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct) => Result(await categories.DeleteAsync(id, ct));

    private ActionResult Result(TicketCategoryResult result) => result.Status switch
    {
        TicketCatalogStatus.Ok => Ok(result.Value),
        TicketCatalogStatus.Created => StatusCode(201, result.Value),
        TicketCatalogStatus.Deleted => NoContent(),
        TicketCatalogStatus.Missing => NotFound(),
        TicketCatalogStatus.Invalid => BadRequest(result.Error),
        _ => Conflict(result.Error),
    };
}
