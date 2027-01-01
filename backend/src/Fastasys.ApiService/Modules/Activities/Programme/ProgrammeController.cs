using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Security;
using Fastasys.ApiService.Services;
using Fastasys.Modules.Activities.Programme;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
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

public sealed record ProgrammePublicationChange(int FestivalYear, bool Published, DateTimeOffset ExpectedActivityUpdatedAt);

[ApiController]
[Route("api/activities/{id:int}/programme-publication")]
[Authorize]
[AuditChanges]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ProgrammePublicationController(IProgrammePublicationOperations programme, FastasysDbContext db,
    IOptions<ConventionOptions> convention) : ControllerBase
{
    [HttpGet]
    [ActivityAccess(ActivityAccessMode.Manage, ActivityResource.Activity)]
    public async Task<IActionResult> Get(int id, CancellationToken ct)
    {
        if (!await CanPublish(ct)) return Forbid();
        var year = (await ConventionOptions.ReadEffectiveAsync(db, convention.Value, ct)).Start?.Year;
        if (year is not (> 1 and < 9999)) return Conflict(new { code = "programme_year_not_configured" });
        var state = await programme.StatusAsync(year.Value, id, ct);
        return state is null ? NotFound() : Ok(state);
    }

    [HttpPut]
    [ActivityAccess(ActivityAccessMode.Manage, ActivityResource.Activity)]
    public async Task<IActionResult> Put(int id, ProgrammePublicationChange change, CancellationToken ct)
    {
        if (!await CanPublish(ct)) return Forbid();
        var year = (await ConventionOptions.ReadEffectiveAsync(db, convention.Value, ct)).Start?.Year;
        if (year is not (> 1 and < 9999) || year != change.FestivalYear)
            return Conflict(new { code = "programme_year_changed" });
        var access = ActivityAccess.Current(HttpContext);
        var result = await programme.SetAsync(year.Value, id, change.Published, change.ExpectedActivityUpdatedAt, access?.ManageTypes ?? [], ct);
        return result switch
        {
            ProgrammePublicationResult.Saved => NoContent(),
            ProgrammePublicationResult.NotFound => NotFound(),
            ProgrammePublicationResult.Forbidden => Forbid(),
            ProgrammePublicationResult.Ineligible => Conflict(new { code = "programme_activity_not_publishable" }),
            _ => Conflict(new { code = "programme_publication_changed" })
        };
    }

    // Revocation takes effect on the next request, without waiting for a staff JWT to expire.
    private Task<bool> CanPublish(CancellationToken ct) => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
        ? db.Users.AsNoTracking().Where(u => u.Id == id && u.IsActive)
            .SelectMany(u => u.UserRoles).SelectMany(r => r.Role.RolePrivileges)
            .AnyAsync(g => g.Privilege.Key == ProgrammeAuthentication.PublishPrivilege, ct)
        : Task.FromResult(false);
}
