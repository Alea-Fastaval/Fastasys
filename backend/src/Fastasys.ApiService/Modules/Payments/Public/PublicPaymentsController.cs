using Fastasys.ApiService.Modules.Payments.Hosted;
using Fastasys.ApiService.ReadProjections.Payments;
using System.Text.Json.Serialization;
using Fastasys.ApiService.Services;
using Fastasys.ApiService.Modules.Payments.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Fastasys.ApiService.Modules.Payments.Public;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PublicPaymentRequest(string? Token);

public sealed record PublicPaymentLine(string? Name, decimal Amount);
public sealed record PublicPaymentSummary(IReadOnlyList<PublicPaymentLine> Lines, decimal Total, int Paid);

public sealed record PublicPaymentPreview(
    string Status,
    decimal? Amount,
    string Currency = "DKK",
    bool CanPay = false,
    bool Simulation = false,
    PublicPaymentSummary? Summary = null
);

public sealed record PublicPaymentStart(
    string Status,
    string? CheckoutUrl = null,
    bool Simulation = false,
    decimal? Amount = null,
    PublicPaymentSummary? Summary = null
);

/// <summary>
/// Authorizes the participant's payment capability against current signup facts. Never calls a payment provider
/// from the HTTP request: hosted checkout is queued and prepared by a durable worker.
/// </summary>
[ApiController]
[Route("api/public/payments")]
[AllowAnonymous]
[EnableCors(SignupClientOptions.CorsPolicy)]
[EnableRateLimiting(SignupClientOptions.QuoteRateLimit)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PublicPaymentsController(ParticipantCheckoutFacts facts, PublicPaymentLinks links,
    IParticipantCheckoutQueue? queue = null, IHostedPaymentOperations? payments = null) : ControllerBase
{
    [HttpPost("preview")]
    public async Task<ActionResult<PublicPaymentPreview>> Preview(PublicPaymentRequest request, CancellationToken ct)
    {
        if (await AuthorizeLink(request, ct) is not { } authorization)
            return Ok(new PublicPaymentPreview("unavailable", null));

        var (ticket, view) = authorization;
        if (view.Amount == 0) return Ok(new PublicPaymentPreview("settled", 0, Summary: view.Summary));
        var simulation = !ticket.Hosted && links.IsSimulationEnabled;
        if (ticket.Hosted && queue?.Enabled == true && payments?.ParticipantCheckoutEnabled() == true)
        {
            var job = await queue.ReadAsync(ticket.ParticipantId, ticket.SubmissionId, ct);
            var status = job?.State switch
            {
                ParticipantCheckoutState.Queued or ParticipantCheckoutState.Processing => "pending",
                ParticipantCheckoutState.ReviewRequired => "reviewRequired",
                _ => "ready",
            };
            return Ok(new PublicPaymentPreview(status, view.Amount, CanPay: status == "ready", Summary: view.Summary));
        }
        return Ok(new PublicPaymentPreview(simulation ? "ready" : "unavailable", view.Amount,
            CanPay: simulation, Simulation: simulation, Summary: view.Summary));
    }

    [HttpPost("start")]
    [EnableRateLimiting(SignupClientOptions.SubmitRateLimit)]
    public async Task<ActionResult<PublicPaymentStart>> Start(PublicPaymentRequest request, CancellationToken ct)
    {
        if (await AuthorizeLink(request, ct) is not { } authorization)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new PublicPaymentStart("unavailable"));
        var (ticket, view) = authorization;
        if (view.Amount == 0)
            return Ok(new PublicPaymentStart("settled", Amount: 0, Summary: view.Summary));
        if (!ticket.Hosted && links.IsSimulationEnabled)
            return Ok(new PublicPaymentStart("ready", links.DevelopmentDemoUrl, Simulation: true,
                Amount: view.Amount, Summary: view.Summary));
        if (!ticket.Hosted || queue?.Enabled != true || payments?.ParticipantCheckoutEnabled() != true)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new PublicPaymentStart("unavailable"));

        var job = await queue.ReadAsync(ticket.ParticipantId, ticket.SubmissionId, ct);
        if (job?.State == ParticipantCheckoutState.ReviewRequired)
            return Ok(new PublicPaymentStart("reviewRequired", Amount: view.Amount, Summary: view.Summary));
        if (await Ready(job, view, ct) is { } checkout)
            return Ok(new PublicPaymentStart("ready", checkout.CheckoutUrl, Amount: view.Amount, Summary: view.Summary));

        await queue.EnqueueAsync(ticket.ParticipantId, ticket.SubmissionId, null, ct);
        if (job?.State is ParticipantCheckoutState.Ready or ParticipantCheckoutState.Unavailable or ParticipantCheckoutState.Settled)
            await queue.RequeueAsync(ticket.ParticipantId, ticket.SubmissionId, ct);
        return Ok(new PublicPaymentStart("pending", Amount: view.Amount, Summary: view.Summary));
    }

    [HttpPost("status")]
    public async Task<ActionResult<PublicPaymentStart>> Status(PublicPaymentRequest request, CancellationToken ct)
    {
        if (await AuthorizeLink(request, ct) is not { } authorization)
            return Ok(new PublicPaymentStart("unavailable"));
        var (ticket, view) = authorization;
        if (view.Amount == 0) return Ok(new PublicPaymentStart("settled", Amount: 0, Summary: view.Summary));
        if (!ticket.Hosted || queue?.Enabled != true || payments?.ParticipantCheckoutEnabled() != true)
            return Ok(new PublicPaymentStart("unavailable", Amount: view.Amount, Summary: view.Summary));
        var job = await queue.ReadAsync(ticket.ParticipantId, ticket.SubmissionId, ct);
        if (await Ready(job, view, ct) is { } checkout)
            return Ok(new PublicPaymentStart("ready", checkout.CheckoutUrl, Amount: view.Amount, Summary: view.Summary));
        var status = job?.State switch
        {
            ParticipantCheckoutState.Queued or ParticipantCheckoutState.Processing => "pending",
            ParticipantCheckoutState.ReviewRequired => "reviewRequired",
            _ => "unavailable",
        };
        return Ok(new PublicPaymentStart(status, Amount: view.Amount, Summary: view.Summary));
    }

    private async Task<(PublicPaymentLinks.Ticket Ticket, ParticipantCheckoutView View)?> AuthorizeLink(
        PublicPaymentRequest request, CancellationToken ct)
    {
        if (links.Read(request.Token) is not { } ticket) return null;
        var view = await facts.ReadAsync(ticket.ParticipantId, ticket.SubmissionId, ct);
        return view is not null && links.Matches(ticket, view.Participant, view.Submission) ? (ticket, view) : null;
    }

    private async Task<HostedPaymentResponse?> Ready(ParticipantCheckoutJob? job, ParticipantCheckoutView view, CancellationToken ct)
    {
        if (job is not { State: ParticipantCheckoutState.Ready, TransactionId: not null } || job.Amount != view.Amount || payments is null)
            return null;
        return await payments.ReadPreparedAsync(view.Participant.Id, job.TransactionId, view.Amount, ct);
    }
}
