using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Modules.Tickets.Categories;

public record TicketCategoryDto(int Id, string NameDa, string NameEn, bool IsArchived, int TicketCount);
public record TicketCategoryFieldsDto(string? NameDa, string? NameEn, bool IsArchived = false);

[ApiController]
[Route("api/ticket-categories")]
[Authorize(Policy = "TicketTypeView")]
public class TicketCategoriesController(FastasysDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<TicketCategoryDto>>> GetAll(CancellationToken ct) =>
        Ok(
            await db.TicketCategories.AsNoTracking()
                .OrderBy(x => x.NameDa)
                .ThenBy(x => x.Id)
                .Select(x => new TicketCategoryDto(
                    x.Id, x.NameDa, x.NameEn, x.IsArchived, db.TicketTypes.Count(t => t.TicketCategoryId == x.Id)
                ))
                .ToListAsync(ct)
        );

    [HttpPost]
    [Authorize(Policy = "TicketTypeManagement")]
    public async Task<ActionResult<TicketCategoryDto>> Create(TicketCategoryFieldsDto dto, CancellationToken ct)
    {
        if (!ValidNames(dto, out var da, out var en))
            return BadRequest(new { reason = "invalidNames" });

        var category = new TicketCategory { NameDa = da, NameEn = en };
        db.TicketCategories.Add(category);
        await db.SaveChangesAsync(ct);
        return StatusCode(201, ToDto(category, 0));
    }

    [HttpPut("{id:int}")]
    [Authorize(Policy = "TicketTypeManagement")]
    public async Task<ActionResult<TicketCategoryDto>> Update(int id, TicketCategoryFieldsDto dto, CancellationToken ct)
    {
        if (!ValidNames(dto, out var da, out var en))
            return BadRequest(new { reason = "invalidNames" });

        var category = await db.TicketCategories.FindAsync([id], ct);
        if (category is null)
            return NotFound();

        category.NameDa = da;
        category.NameEn = en;
        category.IsArchived = dto.IsArchived;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new { reason = "changed" });
        }
        return Ok(ToDto(category, await db.TicketTypes.CountAsync(x => x.TicketCategoryId == id, ct)));
    }

    [HttpPatch("{id:int}/archive")]
    [Authorize(Policy = "TicketTypeManagement")]
    public async Task<ActionResult<TicketCategoryDto>> Archive(int id, CancellationToken ct)
    {
        var category = await db.TicketCategories.FindAsync([id], ct);
        if (category is null)
            return NotFound();

        category.IsArchived = true;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new { reason = "changed" });
        }
        return Ok(ToDto(category, await db.TicketTypes.CountAsync(x => x.TicketCategoryId == id, ct)));
    }

    [HttpDelete("{id:int}")]
    [Authorize(Policy = "TicketTypeManagement")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var category = await db.TicketCategories.FindAsync([id], ct);
        if (category is null)
            return NotFound();

        var count = await db.TicketTypes.CountAsync(x => x.TicketCategoryId == id, ct);
        if (count > 0)
            return InUse(count);

        db.TicketCategories.Remove(category);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return NotFound();
        }
        catch (DbUpdateException e)
            when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation or "23001" })
        {
            // PostgreSQL 18 reports RESTRICT as 23001. Never cascade on a concurrent assignment.
            return InUse(await db.TicketTypes.CountAsync(x => x.TicketCategoryId == id, ct));
        }

        return NoContent();
    }

    private IActionResult InUse(int count) => Conflict(new { reason = "inUse", ticketCount = count });

    private static bool ValidNames(TicketCategoryFieldsDto dto, out string da, out string en)
    {
        da = dto.NameDa?.Trim() ?? "";
        en = dto.NameEn?.Trim() ?? "";
        return da.Length is > 0 and <= TicketCategory.MaxNameLength
            && en.Length is > 0 and <= TicketCategory.MaxNameLength;
    }

    private static TicketCategoryDto ToDto(TicketCategory x, int count) =>
        new(x.Id, x.NameDa, x.NameEn, x.IsArchived, count);
}
