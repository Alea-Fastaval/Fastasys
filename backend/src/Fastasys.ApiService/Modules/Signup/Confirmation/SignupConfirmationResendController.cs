using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Signup.Contracts;
using Fastasys.ApiService.Modules.Communications.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Modules.Signup.Confirmation;

public sealed record SignupConfirmationResendRequest(bool AcknowledgeUncertainDelivery = false);

[ApiController]
[Authorize(Policy = "SignupConfirmationSend")]
[Route("api/management/signup-confirmations/{participantId:int}")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SignupConfirmationResendController(FastasysDbContext db, ISignupConfirmationDispatch dispatch,
    ITemplateMailSender sender, IOptions<SignupConfirmationMailOptions> settings, IHostEnvironment environment) : ControllerBase
{
    [HttpGet("status")]
    public async Task<ActionResult<SignupMailDispatchStatus>> Status(int participantId, CancellationToken ct)
    {
        if (await Latest(participantId, ct) is not int id) return NotFound();
        return await dispatch.ReadStatusAsync(id, ct) is { } status ? Ok(status) : NotFound();
    }

    [HttpPost("resend")]
    public async Task<IActionResult> Resend(int participantId, SignupConfirmationResendRequest request, CancellationToken ct)
    {
        if (!settings.Value.AllowsDelivery(environment) || !settings.Value.HasDeliveryConfiguration || !sender.IsConfigured)
            return StatusCode(503, new { reason = "confirmationDeliveryUnavailable" });
        if (await Latest(participantId, ct) is not int id) return NotFound();
        // This is a deliberate staff resend, not an automatic retry. The worker rechecks
        // latest signup, address and the original protected snapshot before delivery.
        return await dispatch.ResendAsync(id, request.AcknowledgeUncertainDelivery, ct)
            ? Accepted() : Conflict(new { reason = "confirmationResendUnavailable" });
    }

    private Task<int?> Latest(int participantId, CancellationToken ct) => db.SignupSubmissions.AsNoTracking()
        .Where(s => s.ParticipantId == participantId && s.ConfirmedAt != null)
        .OrderByDescending(s => s.ConfirmedAt).ThenByDescending(s => s.Id)
        .Select(s => (int?)s.Id).FirstOrDefaultAsync(ct);
}
