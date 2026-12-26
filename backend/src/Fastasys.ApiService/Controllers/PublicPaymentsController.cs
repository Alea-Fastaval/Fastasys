using System.Data;
using System.Text.Json.Serialization;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Controllers;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PublicPaymentRequest(string? Token);

public sealed record PublicPaymentPreview(
    string Status,
    decimal? Amount,
    string Currency = "DKK",
    bool CanPay = false,
    bool Simulation = false
);

public sealed record PublicPaymentStart(
    string Status,
    string? CheckoutUrl = null,
    bool Simulation = false,
    decimal? Amount = null
);

/// <summary>
/// Read-only participant payment-link preview and explicitly isolated development simulation. The actual checkout must be wired separately, after the provider's
/// verified reconciliation and account configuration have been approved. No endpoint in this controller creates a payment.
/// </summary>
[ApiController]
[Route("api/public/payments")]
[AllowAnonymous]
[EnableCors(SignupClientOptions.CorsPolicy)]
[EnableRateLimiting(SignupClientOptions.QuoteRateLimit)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PublicPaymentsController(FastasysDbContext db, PublicPaymentLinks links) : ControllerBase
{
    [HttpPost("preview")]
    public async Task<ActionResult<PublicPaymentPreview>> Preview(PublicPaymentRequest request, CancellationToken ct)
    {
        if (links.Read(request.Token) is not { } ticket)
            return Ok(new PublicPaymentPreview("unavailable", null));

        // Use the canonical current signup price and amount-paid ledger, not the price or participant provided by the caller.
        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct)
            : null;
        var participant = await db
            .Participants.AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == ticket.ParticipantId, ct);
        var submission = await db
            .SignupSubmissions.AsNoTracking()
            .Where(s => s.ParticipantId == ticket.ParticipantId && s.ConfirmedAt != null)
            .OrderByDescending(s => s.ConfirmedAt)
            .ThenByDescending(s => s.Id)
            .FirstOrDefaultAsync(ct);

        if (participant == null || submission == null || !links.Matches(ticket, participant, submission))
            return Ok(new PublicPaymentPreview("unavailable", null));

        // Junior tickets are governed by a separate workflow (including a reserve list).
        if (
            await db
                .ParticipantTickets.AsNoTracking()
                .AnyAsync(
                    t =>
                        t.ParticipantId == participant.Id
                        && (t.TicketType.Kind == TicketKind.Junior || t.TicketType.Kind == TicketKind.JuniorReserve),
                    ct
                )
        )
            return Ok(new PublicPaymentPreview("unavailable", null));

        var amount = Math.Max(
            0,
            (await ParticipantPrices.LoadAsync(db, participant)).SignupTotal - participant.AmountPaid
        );
        if (tx != null)
            await tx.CommitAsync(ct);

        var simulation = amount > 0 && links.IsSimulationEnabled;
        return Ok(
            new PublicPaymentPreview(
                amount == 0 ? "settled"
                    : simulation ? "ready"
                    : "unavailable",
                amount,
                CanPay: simulation,
                Simulation: simulation
            )
        );
    }

    [HttpPost("start")]
    [EnableRateLimiting(SignupClientOptions.SubmitRateLimit)]
    public async Task<ActionResult<PublicPaymentStart>> Start(PublicPaymentRequest request, CancellationToken ct)
    {
        // The simulation never creates an invoice, sends an email or writes to the actual payment ledger.
        // Revalidate the bearer capability and current outstanding amount at the simulated start as well.
        if (
            links.IsSimulationEnabled
            && (await Preview(request, ct)).Result
                is OkObjectResult { Value: PublicPaymentPreview { Simulation: true, CanPay: true, Amount: > 0 } detail }
        )
            return Ok(
                new PublicPaymentStart("ready", links.DevelopmentDemoUrl, Simulation: true, Amount: detail.Amount)
            );

        return StatusCode(StatusCodes.Status503ServiceUnavailable, new PublicPaymentStart("unavailable"));
    }
}
