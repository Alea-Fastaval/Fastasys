using System.Security.Claims;
using Fastasys.ApiService.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Signup.JuniorWaitlist;

[ApiController]
[Route("api/management/junior-waitlist")]
[Authorize(Policy = "JuniorWaitlistManagement")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class JuniorWaitlistController(FastasysDbContext db, JuniorWaitlistOperations waitlist) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<JuniorWaitlistOverview>> List(CancellationToken ct)
    {
        if (await CurrentActorAsync(ct) is null) return Forbid();
        return Ok(await waitlist.ListAsync(ct));
    }

    [HttpPost("{participantId:int}/offer")]
    public async Task<IActionResult> Offer(int participantId, JuniorOfferRequest request, CancellationToken ct)
    {
        if (await CurrentActorAsync(ct) is not int actor) return Forbid();
        try
        {
            var result = await waitlist.OfferAsync(participantId, actor, request, ct);
            if (result.Offer is { } offered) return Ok(offered);
            return result.Reason switch
            {
                "notFound" => NotFound(),
                "deliveryUnavailable" or "templateUnavailable" or "configurationUnavailable" => StatusCode(503, new { reason = result.Reason }),
                _ => Conflict(new { reason = result.Reason }),
            };
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new { reason = "changed" });
        }
    }

    // Re-read the active grant, as organizer roles can be changed while a JWT remains valid.
    private async Task<int?> CurrentActorAsync(CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return null;
        return await db.Users.AsNoTracking().AnyAsync(u => u.Id == id && u.IsActive && u.UserRoles.Any(ur =>
            ur.Role.Name == "Admin" || ur.Role.RolePrivileges.Any(rp => rp.Privilege.Key == "junior_waitlist_manage")), ct)
            ? id : null;
    }
}
