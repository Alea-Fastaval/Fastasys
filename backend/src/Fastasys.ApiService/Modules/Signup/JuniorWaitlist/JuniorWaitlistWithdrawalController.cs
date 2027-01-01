using Fastasys.ApiService.Data;
using Fastasys.ApiService.ReadProjections.Signup;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Signup.JuniorWaitlist;

[ApiController]
[Route("api/participants/{participantId:int}/junior-offer/withdrawal")]
[Authorize(Policy = "JuniorWaitlistManagement")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class JuniorWaitlistWithdrawalController(FastasysDbContext db, JuniorWaitlistWithdrawal withdrawal) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<JuniorWithdrawalReview>> Review(int participantId, CancellationToken ct)
    {
        if (await JuniorOfferAccess.CurrentActorAsync(db, User, ct) is null) return Forbid();
        var result = await withdrawal.ReviewAsync(participantId, ct);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPost]
    public async Task<IActionResult> Withdraw(int participantId, JuniorOfferRequest request, CancellationToken ct)
    {
        if (await JuniorOfferAccess.CurrentActorAsync(db, User, ct) is not int actor) return Forbid();
        try
        {
            var result = await withdrawal.WithdrawAsync(participantId, actor, request, ct);
            if (result.Withdrawal is { } withdrawn) return Ok(withdrawn);
            return Conflict(new { reason = result.Reason });
        }
        catch (DbUpdateConcurrencyException) { return Conflict(new { reason = "changed" }); }
    }
}
