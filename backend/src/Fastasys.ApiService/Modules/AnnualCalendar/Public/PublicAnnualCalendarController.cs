using Fastasys.ApiService.Conventions;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Fastasys.Modules.AnnualCalendar.Contracts;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Modules.AnnualCalendar.Public;

[ApiController]
[AllowAnonymous]
[Route("api/public/annual-calendar")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PublicAnnualCalendarController(IAnnualCalendarEntries calendar, FastasysDbContext db, IOptions<ConventionOptions> convention, TimeProvider clock)
    : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var year = (await ConventionOptions.ReadEffectiveAsync(db, convention.Value, ct)).Start?.Year;
        var today = ConventionTime.DateAt(clock.GetUtcNow());
        var entries = await calendar.ListPublishedAsync(year, ct);
        return Ok(new { year, today, entries });
    }
}
