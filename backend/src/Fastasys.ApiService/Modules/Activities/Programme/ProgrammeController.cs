using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Services;
using Fastasys.Modules.Activities.Programme;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Modules.Activities.Programme;

public sealed record ProgrammePage(int FestivalYear, string TimeZone, IReadOnlyList<ProgrammeSummary> Activities, int? NextAfterId);
public sealed record ProgrammeDetailResponse(int FestivalYear, string TimeZone, ProgrammeDetail Activity);

[ApiController]
[Route("api/programme/v1/activities")]
[Authorize(Policy = ProgrammeAuthentication.Policy)]
[EnableRateLimiting(ProgrammeAuthentication.ReadRateLimit)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ProgrammeController(IProgrammePublicationOperations programme, FastasysDbContext db,
    IOptions<ConventionOptions> convention) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ProgrammePage>> List([FromQuery] ActivityType? type, [FromQuery] int afterId = 0,
        [FromQuery] int limit = 100, CancellationToken ct = default)
    {
        if (type is { } category && (!Enum.IsDefined(category) || category == ActivityType.System)
            || afterId < 0 || limit is < 1 or > 100)
            return BadRequest();
        var year = await CurrentYear(ct);
        if (year is null) return StatusCode(503);
        var rows = await programme.ListAsync(year.Value, type, afterId, limit, ct);
        return Ok(new ProgrammePage(year.Value, "Europe/Copenhagen", rows, rows.Count == limit ? rows[^1].Id : null));
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ProgrammeDetailResponse>> Detail(int id, CancellationToken ct)
    {
        var year = await CurrentYear(ct);
        if (year is null) return StatusCode(503);
        var detail = await programme.DetailAsync(year.Value, id, ct);
        return detail is null ? NotFound() : Ok(new ProgrammeDetailResponse(year.Value, "Europe/Copenhagen", detail));
    }

    [HttpGet("{id:int}/artwork")]
    public async Task<IActionResult> Artwork(int id, CancellationToken ct)
    {
        var year = await CurrentYear(ct);
        if (year is null) return StatusCode(503);
        var file = await programme.ArtworkAsync(year.Value, id, ct);
        if (file is null) return NotFound();
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
        return File(file.Bytes, file.ContentType);
    }

    private async Task<int?> CurrentYear(CancellationToken ct)
    {
        var year = (await ConventionOptions.ReadEffectiveAsync(db, convention.Value, ct)).Start?.Year;
        return year is > 1 and < 9999 ? year : null;
    }
}
