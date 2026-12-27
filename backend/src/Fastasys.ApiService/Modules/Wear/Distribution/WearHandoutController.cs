using Fastasys.ApiService.Modules.Wear.Contracts;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.ApiService.Modules.Wear.Distribution;

// "Indtast/scan deltager id": a participant id or a scanned badge
public record WearHandoutInputDto(string? Input);

// A line of the result: "{Name}: {Amount} stk.", then " i str. {Size}" when the order has a size
public record WearHandoutItemDto(string Name, int Amount, string? Size);

// The result of "Marker udleveret" or "Undo": the participant (ID and chosen name), their category, which "Marker
// udleveret" shows after each line, and their orders
public record WearHandoutResultDto(
    int ParticipantId,
    string Name,
    string CategoryName,
    IReadOnlyList<WearHandoutItemDto> Items
);

// The scanner sends only the number. The second request identifies the reviewed participant and version.
public record WearHandoutDecisionDto(int ParticipantId, string? Revision);

public record WearHandoutReviewAttributeDto(WearAttributeKind Kind, string Name);

public record WearHandoutReviewItemDto(
    int Id,
    string Name,
    int Amount,
    bool IsReceived,
    IReadOnlyList<WearHandoutReviewAttributeDto> Attributes
);

public record WearHandoutReviewDto(
    int ParticipantId,
    string Name,
    string Revision,
    IReadOnlyList<WearHandoutReviewItemDto> Items
);

// The previous system "Wear-udlevering" (wear/handout, WearModel::markWearReceived and undoReceiveWear): scanning a participant
// hands out all their wear at once, and Undo takes it back. The previous system marked the orders one by one and stopped at the
// first that was already handed out, so the ones before it stayed changed; now nothing changes when it is refused
// (agreed 2026-11-26). The previous system meant to refuse a participant who isn't checked in, but its check of
// '0000-00-00 00:00:00' never fired; it is enforced here (agreed 2026-11-26). An annulled participant is refused too,
// which the previous system didn't do (changed 2026-11-26); Undo isn't, so a handout can still be taken back. The page took
// WearController/* in the previous system; here it takes wear_distribute_edit.
[ApiController]
[Route("api/wear-handout")]
[Authorize(Policy = "WearDistribution")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class WearHandoutController(WearHandoutOperations operations) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<WearHandoutResultDto>> HandOut([FromBody] WearHandoutInputDto dto) =>
        Map(await operations.ChangeAsync(dto.Input, true, CurrentUserId()));

    [HttpPost("undo")]
    public async Task<ActionResult<WearHandoutResultDto>> Undo([FromBody] WearHandoutInputDto dto) =>
        Map(await operations.ChangeAsync(dto.Input, false, CurrentUserId()));

    [HttpPost("review")]
    public async Task<ActionResult<WearHandoutReviewDto>> Review([FromBody] WearHandoutInputDto dto) =>
        Map(await operations.ReviewAsync(dto.Input));

    [HttpPost("confirm")]
    public Task<ActionResult<WearHandoutReviewDto>> Confirm([FromBody] WearHandoutDecisionDto dto) =>
        DecideAsync(dto, true);

    [HttpPost("confirm/undo")]
    public Task<ActionResult<WearHandoutReviewDto>> UndoReviewed([FromBody] WearHandoutDecisionDto dto) =>
        DecideAsync(dto, false);

    private async Task<ActionResult<WearHandoutReviewDto>> DecideAsync(WearHandoutDecisionDto dto, bool received) =>
        dto.ParticipantId < 1 || dto.Revision is not { Length: 64 }
            ? BadRequest(new { message = "Review the wear order before confirming", reason = "reviewChanged" })
            : Map(await operations.DecideAsync(dto.ParticipantId, dto.Revision, received, CurrentUserId()));

    private ActionResult<T> Map<T>(HandoutOutcome<T> outcome)
    {
        if (outcome.Refusal is not { } refusal) return Ok(outcome.Result);
        if (refusal.Kind == HandoutRefusalKind.Blocked)
            return Conflict(new { message = refusal.Message, reason = refusal.Reason, participantId = refusal.ParticipantId });
        if (refusal.Kind == HandoutRefusalKind.Missing)
            return NotFound(new { message = refusal.Message, reason = refusal.Reason });
        return BadRequest(new { message = refusal.Message, reason = refusal.Reason });
    }

    private string? CurrentUserId() => User?.FindFirstValue(ClaimTypes.NameIdentifier);
}
