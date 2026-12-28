using System.Net.Mail;
using System.Security.Claims;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Communications.Contracts;
using Fastasys.ApiService.Modules.Signup.Confirmation;
using Fastasys.ApiService.Modules.Signup.Evaluation;
using Fastasys.ApiService.Modules.Signup.Settings;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.ReadProjections.Signup;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Modules.Signup.Review;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StaffSignupPreviewMailRequest(JsonObject? Signup, string? Lang, decimal? ReviewedTotal, Guid AttemptId);

[ApiController]
[Authorize(Policy = "SignupManagement")]
[Route("api/management/signup-form/preview/confirmation-email")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[EnableRateLimiting(SignupClientOptions.SubmitRateLimit)]
public sealed class StaffSignupPreviewMailController(FastasysDbContext db, SignupEvaluation evaluation,
    SignupStatusReader statusReader, SignupRegistrationSummary summary, ITemplateMailSender sender,
    StaffPreviewMailAttempts attempts, IOptions<SignupConfirmationMailOptions> settings, IConfiguration configuration,
    TimeProvider clock) : ControllerBase
{
    [HttpPost]
    [RequestSizeLimit(256 * 1024)]
    public async Task<IActionResult> Send(StaffSignupPreviewMailRequest request, CancellationToken ct)
    {
        if (request.Signup is null || request.Lang is not ("da" or "en") || request.ReviewedTotal is null || request.AttemptId == Guid.Empty)
            return BadRequest(new { reason = "invalidPreview" });
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var staffId))
            return Forbid();

        // The reviewed draft may contain any fictional email. Only the authenticated, currently active account is a recipient.
        var staff = await db.Users.AsNoTracking().Where(u => u.Id == staffId && u.IsActive)
            .Select(u => new { u.Email }).SingleOrDefaultAsync(ct);
        if (staff is null) return Forbid();
        var recipient = staff.Email.Trim();
        if (!MailAddress.TryCreate(recipient, out var address) || address.Address != recipient)
            return BadRequest(new { reason = "invalidStaffEmail" });

        // A test deliberately does not require the real signup dispatch to be enabled or approved.
        // Never construct a link from an inbound host header or accept a destination from the draft.
        var origin = SignupConfirmationMailOptions.SafeHttps(configuration["TemplateMail:LoginUrl"]) is { } login
            ? SignupConfirmationMailOptions.Origin(login.GetLeftPart(UriPartial.Authority))
            : SignupConfirmationMailOptions.Origin(settings.Value.PublicBaseUrl);
        var contact = settings.Value.ContactEmail;
        if (!MailAddress.TryCreate(contact, out var contactAddress))
            MailAddress.TryCreate(configuration["TemplateMail:From"], out contactAddress);
        if (!sender.IsConfigured || origin is null || contactAddress is null)
            return StatusCode(503, new { reason = "testDeliveryUnavailable" });

        var status = StaffSignupReviewController.ForPreview(await statusReader.ReadAsync(ct));
        var now = clock.GetUtcNow().UtcDateTime;
        var (participant, outcome, context) = await evaluation.EvaluateDetailedAsync(request.Signup, request.Lang, status, null, now, ct);
        if (outcome.HasErrors || outcome.Total != request.ReviewedTotal)
            return Conflict(new { reason = "reviewChanged" });
        var ticketIds = outcome.Plan.TicketTypeIds.ToHashSet();
        if (participant.CategoryId == ParticipantCategory.JuniorId || context.Tickets.Any(t =>
            ticketIds.Contains(t.Id) && t.Kind is TicketKind.Junior or TicketKind.JuniorReserve))
            return BadRequest(new { reason = "standardTemplateOnly" });

        // Reserve before SMTP submission. Never automatically retry an ambiguous response.
        if (!attempts.TryBegin(staffId, request.AttemptId))
            return StatusCode(429, new { reason = "testAlreadyAttempted" });

        var previewLink = new Uri(origin, "/management/signup-preview").AbsoluteUri;
        var content = new SignupConfirmationContent(request.Lang);
        var details = content.PaymentDetails(outcome.Total, participant.AmountPaid);
        if (outcome.Total > participant.AmountPaid)
            details.Add(content.Text("TEST – betalingslink (kun forhåndsvisning, ingen betaling)", "TEST – payment link (preview only, no payment)") + ": " + previewLink);
        else details.Add(content.Text("Der er intet restbeløb.", "There is no outstanding balance."));

        var values = content.Values(status.ConventionStart?.Year ?? now.Year, "TEST",
            content.Text("Testdeltager", "Test participant"),
            await summary.ReadReviewedAsync(participant, outcome.Plan, request.Lang, ct),
            details, previewLink, status.ConventionEnd ?? status.SignupEnd, contactAddress.Address);

        var sent = await sender.SendAsync(SignupConfirmationMail.StandardTemplate, request.Lang, recipient, values, ct, isTest: true);
        return Ok(new { status = sent ? "sent" : "uncertain" });
    }
}
