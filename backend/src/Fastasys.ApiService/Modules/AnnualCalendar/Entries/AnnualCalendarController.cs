using Fastasys.ApiService.Data;
using Fastasys.ApiService.Security;
using Fastasys.ApiService.Services;
using Fastasys.Modules.AnnualCalendar.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Modules.AnnualCalendar.Entries;

[ApiController]
[Authorize]
[Route("api/annual-calendar")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AnnualCalendarController(
    IAnnualCalendarEntries calendar,
    FastasysDbContext db,
    IOptions<ConventionOptions> convention
) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        if (await EffectivePrivileges.ReadCalendarEditorAccessAsync(db, User, ct) is null) return Forbid();
        var year = await ActiveYear(ct);
        var entries = await calendar.ListAsync(year, ct);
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
        return ToResponse(await calendar.DeleteAsync(id, await ActiveYear(ct), stamp, ct));
    }

    private async Task<IActionResult> Save(int? id, AnnualCalendarInput input, CancellationToken ct)
    {
        var access = await EffectivePrivileges.ReadCalendarEditorAccessAsync(db, User, ct);
        if (access is null) return Forbid();
        return ToResponse(await calendar.SaveAsync(id, input, await ActiveYear(ct), access.IsAdmin, ct));
    }

    private IActionResult ToResponse(CalendarWriteResult result) => result.Status switch
    {
        CalendarWriteStatus.Saved => Ok(result.Entry),
        CalendarWriteStatus.Deleted => NoContent(),
        CalendarWriteStatus.Conflict => Conflict(),
        CalendarWriteStatus.NotFound => NotFound(),
        CalendarWriteStatus.Invalid => BadRequest(),
        _ => throw new InvalidOperationException("Unknown annual calendar outcome."),
    };

    private async Task<int?> ActiveYear(CancellationToken ct) =>
        (await ConventionOptions.ReadEffectiveAsync(db, convention.Value, ct)).Start?.Year;
}
