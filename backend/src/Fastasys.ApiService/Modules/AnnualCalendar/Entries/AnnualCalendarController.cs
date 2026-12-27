using System.ComponentModel.DataAnnotations;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.AnnualCalendar.Domain;
using Fastasys.ApiService.Security;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Modules.AnnualCalendar.Entries;

public sealed record AnnualCalendarInput(
    [Range(2000, 2100)] int Year,
    [Required, StringLength(160)] string TitleDa,
    [StringLength(160)] string? TitleEn,
    [StringLength(1200)] string? DescriptionDa,
    [StringLength(1200)] string? DescriptionEn,
    [Required, RegularExpression("^(deadline|signup|festival|planning)$")] string Category,
    DateOnly StartDate,
    DateOnly? EndDate,
    TimeOnly? StartTime,
    bool IsPublic = false,
    Guid? Stamp = null
);

[ApiController]
[Authorize]
[Route("api/annual-calendar")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AnnualCalendarController(FastasysDbContext db, IOptions<ConventionOptions> convention) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        if (await EffectivePrivileges.ReadCalendarEditorAccessAsync(db, User, ct) is null) return Forbid();
        var year = await ActiveYear(ct);
        var entries = await db.AnnualCalendarEntries.AsNoTracking().Where(entry => entry.Year == year)
            .OrderBy(entry => entry.StartDate).ThenBy(entry => entry.StartTime).ThenBy(entry => entry.Id).ToArrayAsync(ct);
        return Ok(new { year, entries });
    }

    [HttpPost]
    public Task<IActionResult> Create(AnnualCalendarInput input, CancellationToken ct) => Save(null, input, ct);

    [HttpPut("{id:int}")]
    public Task<IActionResult> Update(int id, AnnualCalendarInput input, CancellationToken ct) => Save(id, input, ct);

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, [FromQuery] Guid stamp, CancellationToken ct)
    {
        if (await EffectivePrivileges.ReadCalendarEditorAccessAsync(db, User, ct) is null) return Forbid();
        var year = await ActiveYear(ct);
        var entry = await db.AnnualCalendarEntries.SingleOrDefaultAsync(row => row.Id == id && row.Year == year, ct);
        if (entry is null) return NotFound();
        if (stamp != entry.Stamp) return Conflict();
        db.AnnualCalendarEntries.Remove(entry);
        return await Store(ct) ? NoContent() : Conflict();
    }

    private async Task<IActionResult> Save(int? id, AnnualCalendarInput input, CancellationToken ct)
    {
        var access = await EffectivePrivileges.ReadCalendarEditorAccessAsync(db, User, ct);
        if (access is null) return Forbid();
        if (input.Year != await ActiveYear(ct)) return Conflict();
        if (!CalendarRules.IsValid(input.Year, input.TitleDa, input.StartDate, input.EndDate, input.Category))
            return BadRequest();

        var entry = id.HasValue
            ? await db.AnnualCalendarEntries.SingleOrDefaultAsync(row => row.Id == id && row.Year == input.Year, ct)
            : new AnnualCalendarEntry { Year = input.Year };
        if (entry is null) return NotFound();
        if (id.HasValue && entry.Stamp != input.Stamp) return Conflict();
        entry.TitleDa = input.TitleDa.Trim();
        entry.TitleEn = Clean(input.TitleEn);
        entry.DescriptionDa = Clean(input.DescriptionDa);
        entry.DescriptionEn = Clean(input.DescriptionEn);
        entry.Category = input.Category;
        entry.StartDate = input.StartDate;
        entry.EndDate = input.EndDate;
        entry.StartTime = input.StartTime;
        // Granting calendar CRUD does not grant publishing or unpublishing. Existing visibility stays in effect.
        if (access.IsAdmin) entry.IsPublic = input.IsPublic;
        entry.Stamp = Guid.NewGuid();
        if (!id.HasValue) db.AnnualCalendarEntries.Add(entry);
        return await Store(ct) ? Ok(entry) : Conflict();
    }

    private async Task<int?> ActiveYear(CancellationToken ct) =>
        (await ConventionOptions.ReadEffectiveAsync(db, convention.Value, ct)).Start?.Year;

    private async Task<bool> Store(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
