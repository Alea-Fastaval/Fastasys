using System.Data;
using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Controllers;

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

// Infosys "Wear-udlevering" (wear/handout, WearModel::markWearReceived and undoReceiveWear): scanning a participant
// hands out all their wear at once, and Undo takes it back. Infosys marked the orders one by one and stopped at the
// first that was already handed out, so the ones before it stayed changed; now nothing changes when it is refused
// (agreed 2026-11-26). Infosys meant to refuse a participant who isn't checked in, but its check of
// '0000-00-00 00:00:00' never fired; it is enforced here (agreed 2026-11-26). An annulled participant is refused too,
// which Infosys didn't do (changed 2026-11-26); Undo isn't, so a handout can still be taken back. The page took
// WearController/* in Infosys; here it takes wear_distribute_edit.
[ApiController]
[Route("api/wear-handout")]
[Authorize(Policy = "WearDistribution")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class WearHandoutController(InfosysDbContext db, ILogger<WearHandoutController> logger) : ControllerBase
{
    // Keep the original write endpoints for existing clients. The volunteer screen uses the review flow below.
    [HttpPost]
    public Task<ActionResult<WearHandoutResultDto>> HandOut([FromBody] WearHandoutInputDto dto) =>
        ChangeAsync(dto.Input, true, null, ResultAsync);

    [HttpPost("undo")]
    public Task<ActionResult<WearHandoutResultDto>> Undo([FromBody] WearHandoutInputDto dto) =>
        ChangeAsync(dto.Input, false, null, ResultAsync);

    // A read-only action using a body so the scanned value is not part of the URL.
    [HttpPost("review")]
    public async Task<ActionResult<WearHandoutReviewDto>> Review([FromBody] WearHandoutInputDto dto)
    {
        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead)
            : null;
        var (participant, refusal) = await FindParticipantAsync(dto.Input);
        if (participant == null)
            return refusal!;
        if (HandoutRefusal(participant) is { } blocked)
            return blocked;

        var review = await ReviewAsync(participant);
        return review.Items.Count == 0
            ? Refused("noWear", "The participant hasn't ordered wear", participant.Id)
            : Ok(review);
    }

    [HttpPost("confirm")]
    public Task<ActionResult<WearHandoutReviewDto>> Confirm([FromBody] WearHandoutDecisionDto dto) =>
        DecideAsync(dto, true);

    [HttpPost("confirm/undo")]
    public Task<ActionResult<WearHandoutReviewDto>> UndoReviewed([FromBody] WearHandoutDecisionDto dto) =>
        DecideAsync(dto, false);

    private Task<ActionResult<WearHandoutReviewDto>> DecideAsync(WearHandoutDecisionDto dto, bool received) =>
        dto.ParticipantId < 1 || dto.Revision is not { Length: 64 }
            ? Task.FromResult<ActionResult<WearHandoutReviewDto>>(
                BadRequest(new { message = "Review the wear order before confirming", reason = "reviewChanged" })
            )
            : ChangeAsync(null, received, dto.Revision, ReviewAsync, dto.ParticipantId);

    private async Task<ActionResult<T>> ChangeAsync<T>(
        string? input,
        bool received,
        string? expectedRevision,
        Func<Participant, Task<T>> result,
        int? reviewedParticipantId = null
    )
    {
        // The confirmation compares and updates one snapshot. In PostgreSQL two scanners cannot both succeed
        // against the same snapshot. The in-memory functional tests do not support transactions.
        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable)
            : null;
        int? participantId = null;
        try
        {
            var (participant, refusal) = await FindParticipantAsync(input, reviewedParticipantId);
            if (participant == null)
                return refusal!;
            participantId = participant.Id;
            if (received && HandoutRefusal(participant) is { } blocked)
                return blocked;

            if (expectedRevision != null &&
                !string.Equals((await ReviewAsync(participant)).Revision, expectedRevision, StringComparison.Ordinal))
                return Changed(participantId);

            var orders = await db.ParticipantWearOrders
                .Where(o => o.ParticipantId == participant.Id)
                .OrderBy(o => o.Id)
                .ToListAsync();
            if (orders.Count == 0)
                return Refused("noWear", "The participant hasn't ordered wear", participant.Id);

            // Preserve the all-or-nothing handoff. A partly handed out order needs separate resolution, not
            // an accidental second handout or a rollback of goods distributed by another volunteer.
            if (received && orders.Any(o => o.IsReceived))
                return Refused("alreadyReceived", "Some of the participant's wear is already handed out", participant.Id);
            if (!received && orders.Any(o => !o.IsReceived))
                return Refused("notReceived", "Not all of the participant's wear is handed out", participant.Id);

            foreach (var order in orders)
            {
                order.IsReceived = received;
            }
            await db.SaveChangesAsync();

            var response = await result(participant);
            if (tx != null)
                await tx.CommitAsync();

            logger.LogInformation(
                "Wear items {WearOrderIds} of participant {ParticipantId} marked {State} by user {UserId}",
                string.Join(',', orders.Select(o => o.Id)),
                participant.Id,
                received ? "handed out" : "not handed out",
                CurrentUserId()
            );
            return Ok(response);
        }
        catch (Exception exception) when (IsConcurrentChange(exception))
        {
            return Changed(participantId);
        }
    }

    private static bool IsConcurrentChange(Exception exception)
    {
        // The provider can wrap a SQLSTATE under both DbUpdateException and its execution strategy.
        // Match only the known concurrency errors; unrelated failures must not look like stale reviews.
        for (Exception? cause = exception; cause != null; cause = cause.InnerException)
        {
            if (cause is DbUpdateConcurrencyException
                || cause is PostgresException
                {
                    SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected,
                })
                return true;
        }

        return false;
    }

    private ConflictObjectResult Changed(int? participantId) =>
        Conflict(new { message = "The wear order changed; review it again", reason = "reviewChanged", participantId });

    private ConflictObjectResult? HandoutRefusal(Participant participant)
    {
        if (participant.IsAnnulled)
            return Refused("annulled", "The participant is annulled", participant.Id);
        if (participant.CheckedInAt == null)
            return Refused("notCheckedIn", "The participant isn't checked in", participant.Id);
        return null;
    }

    private async Task<WearHandoutReviewDto> ReviewAsync(Participant participant)
    {
        var orders = await WearOrderLoader.LoadAsync(
            db.ParticipantWearOrders.Where(o => o.ParticipantId == participant.Id)
        );
        var versions = new List<WearOrderVersion>();
        if (db.Database.IsNpgsql())
        {
            // PostgreSQL's row version also distinguishes an issue/undo/issue cycle whose final boolean state
            // looks identical. Nothing is written and no application column needs to be introduced.
            versions = await db.Database.SqlQuery<WearOrderVersion>(
                $"""
                SELECT "Id", xmin::text AS "Version"
                FROM participant_wear_orders
                WHERE "ParticipantId" = {participant.Id}
                ORDER BY "Id"
                """
            ).ToListAsync();
        }

        var snapshot = orders.Select(order => new
        {
            order.Id,
            order.WearTypeId,
            order.WearTypeName,
            order.Amount,
            order.IsReceived,
            Attributes = order.Attributes.OrderBy(attribute => attribute.Id),
        });
        var revision = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { participant.Id, Orders = snapshot, Versions = versions }
        )));
        return new WearHandoutReviewDto(
            participant.Id,
            participant.DisplayName(),
            revision,
            orders.Select(order => new WearHandoutReviewItemDto(
                order.Id,
                order.WearTypeName,
                order.Amount,
                order.IsReceived,
                order.Attributes.OrderBy(a => a.Kind).ThenBy(a => a.Position).ThenBy(a => a.Id)
                    .Select(a => new WearHandoutReviewAttributeDto(a.Kind, a.NameDanish)).ToList()
            )).ToList()
        );
    }

    private sealed record WearOrderVersion(int Id, string Version);

    // Infosys WearModel::ajaxWearCrud: the id, or the id in a scanned badge (EANToNumber), must be a participant who
    // isn't marked as a no-show ("Udeblevet")
    private async Task<(Participant? Participant, ActionResult? Refusal)> FindParticipantAsync(
        string? input, int? reviewedParticipantId = null
    )
    {
        input = input?.Trim();
        // Infosys: "bruger id mangler" (PHP's empty(), so "0" too)
        if (reviewedParticipantId == null && (string.IsNullOrEmpty(input) || input == "0"))
            return (null, BadRequest(new { message = "The participant id is missing", reason = "noInput" }));

        var id = reviewedParticipantId ?? ParticipantIdOf(input!, CopenhagenNow().Year);
        var participant =
            id == null ? null : await db.Participants.AsNoTracking().Include(p => p.Category).FirstOrDefaultAsync(p => p.Id == id);
        // Infosys: "ingen bruger med det id"
        if (participant == null)
            return (null, NotFound(new { message = "No participant has that id", reason = "notFound" }));

        // Infosys: "deltageren er ikke tjekket ind endnu"
        if (participant.IsNoShow)
            return (null, Refused("noShow", "The participant is marked as a no-show", participant.Id));

        return (participant, null);
    }

    // A scanned badge's id, or else the number typed
    public static int? ParticipantIdOf(string input, int year)
    {
        var fromBarcode = ParticipantRules.IdFromBarcode(input, year);
        if (fromBarcode is { } barcodeId)
            return barcodeId is > 0 and <= int.MaxValue ? (int)barcodeId : null;

        return int.TryParse(input, NumberStyles.Integer, CultureInfo.InvariantCulture, out var typed) && typed > 0
            ? typed
            : null;
    }

    private async Task<WearHandoutResultDto> ResultAsync(Participant participant)
    {
        var orders = await WearOrderLoader.LoadAsync(
            db.ParticipantWearOrders.Where(o => o.ParticipantId == participant.Id)
        );
        return new WearHandoutResultDto(
            participant.Id,
            participant.DisplayName(),
            participant.Category.Name,
            orders.Select(o => new WearHandoutItemDto(o.Name, o.Amount, o.Size)).ToList()
        );
    }

    private ConflictObjectResult Refused(string reason, string message, int participantId) =>
        Conflict(
            new
            {
                message,
                reason,
                participantId,
            }
        );

    private static DateTime CopenhagenNow() =>
        TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, "Europe/Copenhagen");

    private string? CurrentUserId() => User?.FindFirstValue(ClaimTypes.NameIdentifier);
}
