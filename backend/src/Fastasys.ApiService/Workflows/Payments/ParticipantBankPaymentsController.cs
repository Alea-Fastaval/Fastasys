using Fastasys.ApiService.Modules.Payments.Bank;
using Fastasys.ApiService.Modules.Payments.Hosted;
using Fastasys.ApiService.Conventions;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Fastasys.ApiService.Workflows.Payments;

public record RecordBankPayment(
    DateOnly BookingDate,
    [Required, StringLength(120)] string BankReference,
    [Range(1, 10000000)] int Amount,
    decimal BankFee,
    [StringLength(1000)] string? Note
);

public record ReverseBankPayment([Required, StringLength(1000)] string Reason);
public record ReleaseHostedPayment([Required, StringLength(128)] string InvoiceId,
    [Required, StringLength(500)] string Reason, bool ConfirmedExternallyClosed);

[ApiController]
[Authorize]
[Route("api/participants/{participantId:int}/bank-payments")]
[AuditChanges]
public class ParticipantBankPaymentsController(FastasysDbContext db, IOptions<ConventionOptions> convention, TimeProvider clock, IBankPaymentLedger ledger, IParticipantCoreWrites participants, IHostedPaymentReview? hosted = null) : ControllerBase
{
    public const string Manage = "finance_participant_payment_manage";

    [HttpGet]
    public async Task<IActionResult> List(int participantId, CancellationToken ct)
    {
        if (await Actor(ct) is null) return Forbid();
        var participant = await db.Participants.AsNoTracking().SingleOrDefaultAsync(p => p.Id == participantId, ct);
        if (participant is null) return NotFound();

        var rows = await ledger.ListAsync(participantId, ct);
        var year = await FestivalYear(ct);
        return Ok(new
        {
            participant.AmountPaid,
            festivalYear = year,
            canRecord = year.HasValue && !participant.IsAnnulled,
            entries = rows,
            hostedAttempts = hosted is null ? [] : await hosted.ListAsync(participantId, ct),
        });
    }

    [HttpPost]
    public async Task<IActionResult> Record(int participantId, RecordBankPayment input, CancellationToken ct)
    {
        var actor = await Actor(ct);
        if (actor is null) return Forbid();
        var year = await FestivalYear(ct);
        if (year is null) return Conflict(new { reason = "missingFestivalYear" });
        var now = clock.GetUtcNow();
        var today = ConventionTime.DateAt(now);
        if (input.BookingDate == default || input.BookingDate > today || input.Amount is < 1 or > 10000000 ||
            input.BankFee is < 0 or > 10000000 || decimal.Round(input.BankFee, 2) != input.BankFee ||
            string.IsNullOrWhiteSpace(input.BankReference))
            return BadRequest(new { reason = "invalidPayment" });

        var participant = await db.Participants.AsNoTracking().SingleOrDefaultAsync(p => p.Id == participantId, ct);
        if (participant is null) return NotFound();
        if (participant.IsAnnulled) return Conflict(new { reason = "participantAnnulled" });
        if ((long)participant.AmountPaid + input.Amount > int.MaxValue) return Conflict(new { reason = "balanceRange" });

        var bankReference = input.BankReference.Trim();
        if (await ledger.HasReferenceAsync(year.Value, bankReference, ct))
            return Conflict(new { reason = "duplicateBankReference" });

        var draft = new BankPaymentDraft(year.Value, input.BookingDate, bankReference, input.Amount, input.BankFee,
            string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim(), actor.Value, now.UtcDateTime);
        return await Save(participant, input.Amount, now.UtcDateTime,
            transaction => ledger.RecordAsync(participantId, draft, transaction, ct), ct);
    }

    [HttpPost("{paymentId:int}/reverse")]
    public async Task<IActionResult> Reverse(int participantId, int paymentId, ReverseBankPayment input, CancellationToken ct)
    {
        var actor = await Actor(ct);
        if (actor is null) return Forbid();
        if (string.IsNullOrWhiteSpace(input.Reason)) return BadRequest(new { reason = "reversalReasonRequired" });
        var payment = await ledger.FindAsync(participantId, paymentId, ct);
        if (payment is null) return NotFound();
        if (payment.ReversedAt.HasValue) return Conflict(new { reason = "alreadyReversed" });
        if (payment.FestivalYear != await FestivalYear(ct)) return Conflict(new { reason = "closedFestivalYear" });

        var participant = await db.Participants.AsNoTracking().SingleAsync(row => row.Id == participantId, ct);
        if ((long)participant.AmountPaid - payment.Amount < int.MinValue) return Conflict(new { reason = "balanceRange" });
        var now = clock.GetUtcNow().UtcDateTime;
        return await Save(participant, -payment.Amount, now,
            transaction => ledger.ReverseAsync(participantId, paymentId, actor.Value, input.Reason.Trim(), now, transaction, ct), ct);
    }

    [HttpPost("~/api/participants/{participantId:int}/hosted-payments/{paymentId:int}/release")]
    public async Task<IActionResult> ReleaseHosted(int participantId, int paymentId, ReleaseHostedPayment input, CancellationToken ct)
    {
        var actor = await Actor(ct);
        if (actor is null) return Forbid();
        if (!input.ConfirmedExternallyClosed || string.IsNullOrWhiteSpace(input.InvoiceId) || input.InvoiceId.Length > 128
            || string.IsNullOrWhiteSpace(input.Reason) || input.Reason.Length > 500)
            return BadRequest(new { reason = "externalClosureConfirmationRequired" });
        if (hosted is null || !await hosted.ReleaseExternallyClosedAsync(participantId, paymentId, input.InvoiceId,
                actor.Value, input.Reason.Trim(), ct))
            return Conflict(new { reason = "hostedPaymentChanged" });
        return NoContent();
    }

    private async Task<int?> Actor(CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return null;
        return await db.Users.AsNoTracking().AnyAsync(user => user.Id == id && user.IsActive &&
            user.UserRoles.Any(role => role.Role.RolePrivileges.Any(grant => grant.Privilege.Key == Manage)), ct) ? id : null;
    }

    private async Task<int?> FestivalYear(CancellationToken ct)
    {
        var config = await ConventionOptions.ReadEffectiveAsync(db, convention.Value, ct);
        return config.Start?.Year;
    }

    private async Task<IActionResult> Save(Participant participant, int delta, DateTime now,
        Func<System.Data.Common.DbTransaction, Task<BankPaymentEntry>> write, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            // The owned bank record, canonical participant balance and committed audit use one actual PostgreSQL transaction.
            var entry = await write(transaction.GetDbTransaction());
            await participants.ApplyPaymentBalanceAsync(participant.Id, participant.AmountPaid, participant.CheckedInAt, delta, now, transaction.GetDbTransaction(), ct);
            // Keep the response from the committed value, not a stale tracked projection.
            var amountPaid = checked(participant.AmountPaid + delta);
            await transaction.CommitAsync(ct);
            return Ok(new { amountPaid, entry });
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new { reason = "paymentChanged" });
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Conflict(new { reason = "duplicateBankReference" });
        }
    }
}
