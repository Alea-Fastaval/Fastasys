using Fastasys.ApiService.Modules.Outlets.Contracts;
using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Security;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Controllers;

[ApiController]
[Route("api/admin/access-preview")]
[Authorize(Roles = RequireActiveAdminFilter.Role)]
[TypeFilter(typeof(RequireActiveAdminFilter))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AccessPreviewController(FastasysDbContext db, AccessPreview preview, ILogger<AccessPreviewController> logger, IOutletMembershipFacts outlets)
    : ControllerBase
{
    [HttpPost("{targetId:int}")]
    public async Task<ActionResult<AccessPreviewSession>> Start(int targetId, CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId)) return Forbid();
        var target = await AccessPreview.LoadTargetAsync(db, outlets, targetId, ct);
        if (target is null) return NotFound();

        var bearer = Request.Headers.Authorization.ToString();
        if (string.IsNullOrWhiteSpace(bearer)) return Forbid();
        var expiresAt = DateTimeOffset.UtcNow.AddMinutes(20);
        logger.LogInformation("Access preview started: admin {ActorUserId}, target {TargetUserId}", actorId, targetId);
        return Ok(new AccessPreviewSession(preview.Start(bearer, actorId, targetId, expiresAt), actorId, expiresAt, target));
    }
}

public sealed record AccessPreviewSession(string Ticket, int ActorId, DateTimeOffset ExpiresAt, UserInfoDto User);
