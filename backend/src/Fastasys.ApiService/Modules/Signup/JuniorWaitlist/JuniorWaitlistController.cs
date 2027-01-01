using Fastasys.ApiService.ReadProjections.Signup;
using Fastasys.ApiService.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Signup.JuniorWaitlist;

[ApiController]
[Route("api/participants/{participantId:int}/junior-offer")]
[Authorize(Policy = "JuniorWaitlistManagement")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class JuniorWaitlistController(FastasysDbContext db, JuniorWaitlistOperations waitlist) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<JuniorOfferReview>> Review(int participantId, CancellationToken ct)
    {
        if (await CurrentActorAsync(ct) is null) return Forbid();
        var review = await waitlist.ReviewAsync(participantId, ct);
        return review is null ? NotFound() : Ok(review);
    }

    [HttpPost]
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

    private Task<int?> CurrentActorAsync(CancellationToken ct) => JuniorOfferAccess.CurrentActorAsync(db, User, ct);
}
