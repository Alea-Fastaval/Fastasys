using System.Security.Claims;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Controllers;

[ApiController]
[Route("api/admin/participants/{participantId:int}/signup-access")]
[Authorize(Roles = RequireActiveAdminFilter.Role)]
[TypeFilter(typeof(RequireActiveAdminFilter))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ParticipantSignupAccessAdminController(IParticipantSignupAccess access, TimeProvider clock) : ControllerBase
{
    [HttpPost("revoke")]
    public async Task<IActionResult> Revoke(int participantId, CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor)) return Forbid();
        return await access.RevokeAsync(participantId, ct, actor, clock.GetUtcNow().UtcDateTime) ? NoContent() : NotFound();
    }
}
