using Fastasys.ApiService.Data;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Modules.AnnualCalendar.Public;

public sealed record PublicAnnualCalendarEntry(
    int Id,
    string TitleDa,
    string? TitleEn,
    string? DescriptionDa,
    string? DescriptionEn,
    string Category,
    DateOnly StartDate,
    DateOnly? EndDate,
    TimeOnly? StartTime
);

[ApiController]
[AllowAnonymous]
[Route("api/public/annual-calendar")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PublicAnnualCalendarController(FastasysDbContext db, IOptions<ConventionOptions> convention, TimeProvider clock)
    : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var year = (await ConventionOptions.ReadEffectiveAsync(db, convention.Value, ct)).Start?.Year;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(clock.GetUtcNow(), "Europe/Copenhagen").DateTime);
        var entries = await db.AnnualCalendarEntries.AsNoTracking().Where(entry => entry.Year == year && entry.IsPublic)
            .OrderBy(entry => entry.StartDate).ThenBy(entry => entry.StartTime).ThenBy(entry => entry.Id)
            .Select(entry => new PublicAnnualCalendarEntry(entry.Id, entry.TitleDa, entry.TitleEn, entry.DescriptionDa,
                entry.DescriptionEn, entry.Category, entry.StartDate, entry.EndDate, entry.StartTime)).ToArrayAsync(ct);
        return Ok(new { year, today, entries });
    }
}
