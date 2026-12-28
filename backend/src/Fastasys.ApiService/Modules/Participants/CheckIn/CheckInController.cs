using Fastasys.ApiService.Workflows.Participants;
using System.Security.Claims;
using Fastasys.ApiService.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.Participants.CheckIn;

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
public class CheckInController(RecordArrival arrival, ILogger<CheckInController> logger) : ControllerBase
{
    [HttpPost("api/check-in")]
    public async Task<ActionResult<CheckInResultDto>> CheckIn([FromBody] CheckInInputDto dto, CancellationToken ct)
        => Result(await arrival.CheckInAsync(dto.Input, false, ct));

    [HttpPost("api/participants/{id:int}/check-in")]
    public async Task<ActionResult<CheckInResultDto>> CheckInParticipant(int id, [FromBody] ParticipantCheckInDto dto, CancellationToken ct)
        => Result(await arrival.CheckInByIdAsync(id, dto.AddPaymentNote, ct));

    [HttpPost("api/check-in/undo")]
    public async Task<ActionResult<CheckInUndoResultDto>> Undo([FromBody] CheckInInputDto dto, CancellationToken ct)
    {
        var result = await arrival.UndoAsync(dto.Input, ct);
        if (result.Failure is { } failure) return Refused(failure);
        var saved = result.Value!;
        logger.LogInformation("Participant {ParticipantId} marked not checked in by user {UserId}", saved.ParticipantId, CurrentUserId());
        return Ok(saved);
    }

    private ActionResult<CheckInResultDto> Result(ArrivalResult<CheckInResultDto> result)
    {
        if (result.Failure is { } failure) return Refused(failure);
        var saved = result.Value!;
        logger.LogInformation("Participant {ParticipantId} checked in by user {UserId}", saved.ParticipantId, CurrentUserId());
        return Ok(saved);
    }

    private ActionResult Refused(ArrivalFailure failure) => failure.Reason switch
    {
        "noInput" => BadRequest(new { message = failure.Message, reason = failure.Reason }),
        "notFound" => NotFound(new { message = failure.Message, reason = failure.Reason }),
        _ => Conflict(new { message = failure.Message, reason = failure.Reason, participantId = failure.ParticipantId }),
    };

    private string? CurrentUserId() => User?.FindFirstValue(ClaimTypes.NameIdentifier);
}
