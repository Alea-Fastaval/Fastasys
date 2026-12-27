using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.CheckIn.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Controllers;

// "Indtast/scan deltager id": a participant id or a scanned badge
public record CheckInInputDto(string? Input);

// The participant page's "Check in". AddPaymentNote: the user chose "Marker betalt og fortsæt" in the dialog about
// the amount owed, so the Økonomi-note gets "Deltageren har betalt {balance} ved checkin {date}".
public record ParticipantCheckInDto
{
    public bool AddPaymentNote { get; init; }
}

// A check-in, for the result lines. Balance is what was settled (the previous system's checkin_balance): positive, "Deltageren
// skylder at betale {Balance} kr."; negative, "Deltageren skal have {-Balance} kr. tilbage."; 0, nothing.
// SleepsOnPremises: "Deltageren sover på Fastaval." IsUnder18: "Deltageren er under 18 år."
public record CheckInResultDto(int ParticipantId, string Name, int Balance, bool SleepsOnPremises, bool IsUnder18);

// An undone check-in: "{Name} (ID: {ParticipantId}) er nu markeret ikke-tjekket-ind"
public record CheckInUndoResultDto(int ParticipantId, string Name);

/// <summary>
/// The previous system check-in (ParticipantController::checkin and checkinAjax, ParticipantModel::markCheckedin and
/// undoCheckedin; checkin_interface.js and participant.js), ported 2026-12-08:
/// - The desk "Check-in-registrering" checks a participant in by id or badge, and Undo takes the last one back.
/// - The participant page's "Check in" does the same for the participant shown, after asking about the amount owed.
/// Check-in settles the difference between the check-in total (Deltagere::calcRealTotal) and the amount paid: it
/// stores it as CheckInBalance and sets AmountPaid to the total (the previous system's money model, approved 2026-12-08).
/// Changes from the previous system (agreed in the plan of 2026-12-08, or security fixes):
/// - Participant editors and the check-in privilege (checkin_edit, given to Infonaut) may use it (the previous system: Infonaut
///   and Admin).
/// - An annulled participant is refused.
/// - Undo restores the amount paid from the stored balance; the previous system took it from the browser (previously_paid), so
///   anyone could set any amount paid (security fix).
/// - The participant page's Økonomi-note line is written by the server with the balance it settled, in the same save
///   as the check-in; the previous system wrote the note from the browser first, with the amount shown on the page.
/// - Names are the chosen name (nickname, else the legal name), as everywhere in Fastasys.
/// </summary>
[ApiController]
[Authorize(Policy = "CheckIn")]
[AuditChanges]
public class CheckInController(
    FastasysDbContext db,
    IOptions<ConventionOptions> convention,
    TimeProvider clock,
    ILogger<CheckInController> logger,
    ICheckInChangePublisher changes
) : ControllerBase
{
    // The desk's "Check-in" (mark-checkedin)
    [HttpPost("api/check-in")]
    public async Task<ActionResult<CheckInResultDto>> CheckIn([FromBody] CheckInInputDto dto, CancellationToken ct)
    {
        var (participant, refusal) = await FindParticipantAsync(dto.Input, ct);
        if (participant == null)
            return refusal!;

        return await CheckInAsync(participant, addPaymentNote: false, ct);
    }

    // The desk's "Undo" (undo-checkedin)
    [HttpPost("api/check-in/undo")]
    public async Task<ActionResult<CheckInUndoResultDto>> Undo([FromBody] CheckInInputDto dto, CancellationToken ct)
    {
        var (participant, refusal) = await FindParticipantAsync(dto.Input, ct);
        if (participant == null)
            return refusal!;

        // The previous system meant to refuse a participant who isn't checked in ("deltageren (ID: {id}) er ikke tjekket ind."), but
        // its check (!strtotime('0000-00-00 00:00:00')) never fires on PHP 8, so the undo always succeeds. Kept as it
        // is; the desk only offers Undo right after a check-in.

        // The previous system restored the amount paid only when the check-in had settled a difference (the browser sent
        // previously_paid only then), and then cleared the balance. A balance of 0 stayed 0, so "Afregnet ved check-in"
        // shows 0 after the undo; that is kept.
        var previousCheckIn = participant.CheckedInAt;
        var changed = previousCheckIn is not null;
        if (participant.CheckInBalance is int balance && balance != 0)
        {
            changed = true;
            participant.AmountPaid -= balance;
            participant.CheckInBalance = null;
        }
        participant.CheckedInAt = null;
        participant.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            if (await CurrentCheckInAsync(participant.Id, ct) != previousCheckIn)
                return Refused("checkInChanged", "The participant check-in status changed. Reload and retry.", participant.Id);
            return Refused("paymentChanged", "The participant balance changed. Reload and retry.", participant.Id);
        }

        if (changed) await changes.PublishAsync();

        logger.LogInformation(
            "Participant {ParticipantId} marked not checked in by user {UserId}",
            participant.Id,
            CurrentUserId()
        );
        return Ok(new CheckInUndoResultDto(participant.Id, participant.DisplayName()));
    }

    // The participant page's "Check in"
    [HttpPost("api/participants/{id:int}/check-in")]
    public async Task<ActionResult<CheckInResultDto>> CheckInParticipant(
        int id,
        [FromBody] ParticipantCheckInDto dto,
        CancellationToken ct
    )
    {
        var participant = await db.Participants.SingleOrDefaultAsync(p => p.Id == id, ct);
        if (participant == null)
            return NotFound(new { message = "No participant has that id", reason = "notFound" });

        return await CheckInAsync(participant, dto.AddPaymentNote, ct);
    }

    private async Task<ActionResult<CheckInResultDto>> CheckInAsync(
        Participant participant,
        bool addPaymentNote,
        CancellationToken ct
    )
    {
        // The previous system: "deltageren (ID: {id}) er allerede tjekket ind."
        if (participant.CheckedInAt != null)
            return Refused("alreadyCheckedIn", "The participant is already checked in", participant.Id);
        // Not in the previous system (agreed 2026-12-08)
        if (participant.IsAnnulled)
            return Refused("annulled", "The participant is annulled", participant.Id);

        var now = clock.GetUtcNow().UtcDateTime;
        participant.CheckedInAt = now;
        participant.UpdatedAt = now;

        var balance = Settle(participant, (await ParticipantPrices.LoadAsync(db, participant)).CheckInTotal);
        if (addPaymentNote && balance != 0)
        {
            participant.PaymentNote = AppendLine(
                participant.PaymentNote,
                PaymentNoteLine(balance, ParticipantRules.DanishDate(now))
            );
        }

        var sleepsOnPremises = await db.ParticipantTickets.AnyAsync(
            t => t.ParticipantId == participant.Id && t.TicketType.Kind == TicketKind.Sleeping,
            ct
        );
        var dates = await ConventionOptions.ReadEffectiveAsync(db, convention.Value, ct);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            if (await CurrentCheckInAsync(participant.Id, ct) is not null)
                return Refused("alreadyCheckedIn", "The participant is already checked in", participant.Id);
            return Refused("paymentChanged", "The participant balance changed. Reload and retry.", participant.Id);
        }

        await changes.PublishAsync();

        logger.LogInformation(
            "Participant {ParticipantId} checked in by user {UserId}",
            participant.Id,
            CurrentUserId()
        );
        return Ok(
            new CheckInResultDto(
                participant.Id,
                participant.DisplayName(),
                balance,
                sleepsOnPremises,
                ParticipantRules.IsUnder18(participant.BirthDate, dates.Start)
            )
        );
    }

    // The previous system markCheckedin: when the amount paid isn't the check-in total, the difference is settled: checkin_balance
    // = total - paid, and paid = total; otherwise the balance is 0. The previous system stored both in whole-krone columns, so a
    // total with øre is rounded half away from zero, as MySQL rounds a decimal into an integer column.
    public static int Settle(Participant participant, decimal checkInTotal)
    {
        var total = (int)Math.Round(checkInTotal, MidpointRounding.AwayFromZero);
        var balance = total - participant.AmountPaid;
        participant.CheckInBalance = balance;
        participant.AmountPaid = total;
        return balance;
    }

    // The previous system participant.js markPaymentMade: "Deltageren har betalt {difference} ved checkin {date}", with the
    // browser's date. Its date text has a bug ("-0" before every month, so October is "-010", and no zero before a
    // day); here it is the Danish date as yyyy-MM-dd, which is the same text for the 10th to the 31st of March.
    public static string PaymentNoteLine(int balance, DateOnly date) =>
        $"Deltageren har betalt {balance} ved checkin {date:yyyy-MM-dd}";

    // The previous system adds the line after a line break, also to an empty note (which then starts with a blank line)
    public static string AppendLine(string note, string line) => note + "\n" + line;

    // The previous system ParticipantModel::ajaxWearCrud: the id, or the id in a scanned badge (EANToNumber)
    private async Task<(Participant? Participant, ActionResult? Refusal)> FindParticipantAsync(
        string? input,
        CancellationToken ct
    )
    {
        // The previous system: "bruger id mangler" (PHP's empty(), so "0" too)
        if (string.IsNullOrEmpty(input) || input == "0")
            return (null, BadRequest(new { message = "The participant id is missing", reason = "noInput" }));

        var year = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(clock.GetUtcNow(), "Europe/Copenhagen").Year;
        var id = WearHandoutController.ParticipantIdOf(input, year);
        var participant = id == null ? null : await db.Participants.SingleOrDefaultAsync(p => p.Id == id, ct);
        // The previous system: "ingen bruger med det id"
        if (participant == null)
            return (null, NotFound(new { message = "No participant has that id", reason = "notFound" }));

        return (participant, null);
    }

    private Task<DateTime?> CurrentCheckInAsync(int id, CancellationToken ct) =>
        db.Participants.AsNoTracking().Where(p => p.Id == id).Select(p => p.CheckedInAt).SingleOrDefaultAsync(ct);

    private ConflictObjectResult Refused(string reason, string message, int participantId) =>
        Conflict(
            new
            {
                message,
                reason,
                participantId,
            }
        );

    private string? CurrentUserId() => User?.FindFirstValue(ClaimTypes.NameIdentifier);
}
