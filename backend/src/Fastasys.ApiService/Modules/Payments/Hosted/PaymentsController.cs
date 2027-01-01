using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.ReadProjections.Payments;
using Fastasys.ApiService.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Payments.Hosted;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = RequireActiveAdminFilter.Role)]
[TypeFilter(typeof(RequireActiveAdminFilter))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[AuditChanges]
public sealed class PaymentsController(
    FastasysDbContext db,
    IHostedPaymentOperations payments,
    IPaymentPriceFacts priceFacts,
    IParticipantTicketFacts tickets
) : ControllerBase
{
    [HttpPost("create")]
    [ProducesResponseType<HostedPaymentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> CreatePayment(CreatePaymentRequestDto request, CancellationToken ct)
    {
        if (!payments.PilotEnabled()) return Unavailable();
        // This is a staff-only pilot for one synthetic registration in an isolated test association.
        // It must not be used by the public signup client yet.
        if (request.ParticipantId != payments.TestParticipantId) return NotFound();

        var participant = await db.Participants.SingleOrDefaultAsync(p => p.Id == request.ParticipantId, ct);
        if (participant is null) return NotFound();
        if (participant.IsAnnulled || participant.CheckedInAt.HasValue || !ParticipantCheckoutEligibility.Allows(participant.CategoryId,
            (await tickets.ReadPricesAsync(participant.Id, ct)).Select(ticket => ticket.Kind)))
            return Conflict(new { reason = "participantNotEligible" });

        // Use the canonical server-side signup price, not a client-supplied price, original quote,
        // or amount from a return URL. The current participant balance accepts whole DKK.
        var price = await priceFacts.ReadAsync(participant.Id, participant.OriginalPrice ?? 0, participant.FinancialSupport,
            participant.OrganizerAreaId, participant.GameActivityId, ct);
        var amount = price.SignupTotal - participant.AmountPaid;

        var outcome = await payments.CreateAsync(participant.Id, amount, new PaymentContact(participant.FirstName, participant.LastName, participant.Email, participant.PhoneNumber), ct);
        return Outcome(outcome);
    }

    [HttpGet("{transactionId}/status")]
    [ProducesResponseType<PaymentStatusResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> GetStatus(string transactionId, CancellationToken ct)
    {
        return Outcome(await payments.GetStatusAsync(transactionId, ct));
    }

    private IActionResult Unavailable() => StatusCode(StatusCodes.Status503ServiceUnavailable, new { reason = "paymentPilotUnavailable" });
    private IActionResult Outcome(HostedPaymentOutcome outcome) => outcome.Body is null
        ? StatusCode(outcome.StatusCode)
        : StatusCode(outcome.StatusCode, outcome.Body);
}
