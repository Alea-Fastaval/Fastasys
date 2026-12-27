using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Fastasys.ApiService.Modules.Payments.Bank;

public record RecordBankPayment(
    DateOnly BookingDate,
    [Required, StringLength(120)] string BankReference,
    [Range(1, 10000000)] int Amount,
    decimal BankFee,
    [StringLength(1000)] string? Note
);

public record ReverseBankPayment([Required, StringLength(1000)] string Reason);

[ApiController]
[Authorize]
[Route("api/participants/{participantId:int}/bank-payments")]
[AuditChanges]
public class ParticipantBankPaymentsController(FastasysDbContext db, IOptions<ConventionOptions> convention, TimeProvider clock) : ControllerBase
{
    public const string Manage = "finance_participant_payment_manage";

    [HttpGet]
    public async Task<IActionResult> List(int participantId, CancellationToken ct)
    {
        if (await Actor(ct) is null) return Forbid();
        var participant = await db.Participants.AsNoTracking().SingleOrDefaultAsync(p => p.Id == participantId, ct);
        if (participant is null) return NotFound();

        var rows = await db.ParticipantBankPayments.AsNoTracking().Where(row => row.ParticipantId == participantId)
            .OrderByDescending(row => row.BookingDate).ThenByDescending(row => row.Id).ToListAsync(ct);
        var year = await FestivalYear(ct);
        return Ok(new
        {
            participant.AmountPaid,
            festivalYear = year,
            canRecord = year.HasValue && !participant.IsAnnulled,
            entries = rows.Select(Entry),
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
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(now, "Europe/Copenhagen").DateTime);
        if (input.BookingDate == default || input.BookingDate > today || input.Amount is < 1 or > 10000000 ||
            input.BankFee is < 0 or > 10000000 || decimal.Round(input.BankFee, 2) != input.BankFee ||
            string.IsNullOrWhiteSpace(input.BankReference))
            return BadRequest(new { reason = "invalidPayment" });

        var participant = await db.Participants.SingleOrDefaultAsync(p => p.Id == participantId, ct);
        if (participant is null) return NotFound();
        if (participant.IsAnnulled) return Conflict(new { reason = "participantAnnulled" });
        if ((long)participant.AmountPaid + input.Amount > int.MaxValue) return Conflict(new { reason = "balanceRange" });

        var bankReference = input.BankReference.Trim();
        var normalized = bankReference.ToUpperInvariant();
        if (await db.ParticipantBankPayments.AnyAsync(row => row.FestivalYear == year.Value &&
            row.NormalizedReference == normalized && row.ReversedAt == null, ct))
            return Conflict(new { reason = "duplicateBankReference" });

        var payment = new ParticipantBankPayment
        {
            ParticipantId = participantId,
            FestivalYear = year.Value,
            BookingDate = input.BookingDate,
            BankReference = bankReference,
            NormalizedReference = normalized,
            Amount = input.Amount,
            BankFee = input.BankFee,
            Note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim(),
            RecordedBy = actor.Value,
            RecordedAt = now.UtcDateTime,
        };
        db.ParticipantBankPayments.Add(payment);
        participant.AmountPaid += payment.Amount;
        participant.UpdatedAt = now.UtcDateTime;
        var error = await Save(ct);
        return error ?? Ok(new { participant.AmountPaid, entry = Entry(payment) });
    }

    [HttpPost("{paymentId:int}/reverse")]
    public async Task<IActionResult> Reverse(int participantId, int paymentId, ReverseBankPayment input, CancellationToken ct)
    {
        var actor = await Actor(ct);
        if (actor is null) return Forbid();
        if (string.IsNullOrWhiteSpace(input.Reason)) return BadRequest(new { reason = "reversalReasonRequired" });
        var payment = await db.ParticipantBankPayments.SingleOrDefaultAsync(
            row => row.ParticipantId == participantId && row.Id == paymentId, ct);
        if (payment is null) return NotFound();
        if (payment.ReversedAt.HasValue) return Conflict(new { reason = "alreadyReversed" });
        if (payment.FestivalYear != await FestivalYear(ct)) return Conflict(new { reason = "closedFestivalYear" });

        var participant = await db.Participants.SingleAsync(row => row.Id == participantId, ct);
        if ((long)participant.AmountPaid - payment.Amount < int.MinValue) return Conflict(new { reason = "balanceRange" });
        var now = clock.GetUtcNow().UtcDateTime;
        payment.ReversedAt = now;
        payment.ReversedBy = actor;
        payment.ReversalReason = input.Reason.Trim();
        participant.AmountPaid -= payment.Amount;
        participant.UpdatedAt = now;
        var error = await Save(ct);
        return error ?? Ok(new { participant.AmountPaid, entry = Entry(payment) });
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

    private async Task<IActionResult?> Save(CancellationToken ct)
    {
        try
        {
            // Audit record and canonical balance are saved in one transaction. AmountPaidLogInterceptor also sees it.
            await db.SaveChangesAsync(ct);
            return null;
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

    private static object Entry(ParticipantBankPayment row) => new
    {
        row.Id,
        row.FestivalYear,
        row.BookingDate,
        row.BankReference,
        row.Amount,
        row.BankFee,
        row.Note,
        row.RecordedBy,
        row.RecordedAt,
        row.ReversedBy,
        row.ReversedAt,
        row.ReversalReason,
    };
}
