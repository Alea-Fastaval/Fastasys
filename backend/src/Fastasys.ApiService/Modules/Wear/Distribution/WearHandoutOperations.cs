using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Wear.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Modules.Wear.Distribution;

public enum HandoutRefusalKind { Invalid, Missing, Blocked }
public sealed record HandoutRefusalFact(HandoutRefusalKind Kind, string Message, string Reason, int? ParticipantId);
public sealed record HandoutOutcome<T>(T? Result, HandoutRefusalFact? Refusal);

public sealed class WearHandoutOperations(FastasysDbContext db, ILogger<WearHandoutController> logger, IParticipantEligibility eligibility)
{
    public Task<HandoutOutcome<WearHandoutResultDto>> ChangeAsync(string? input, bool received, string? userId) =>
        ChangeAsync(input, received, null, ResultAsync, userId);

    public Task<HandoutOutcome<WearHandoutReviewDto>> DecideAsync(int participantId, string revision, bool received, string? userId) =>
        ChangeAsync(null, received, revision, ReviewAsync, userId, participantId);

    public async Task<HandoutOutcome<WearHandoutReviewDto>> ReviewAsync(string? input)
    {
        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead)
            : null;
        var (participant, refusal) = await FindParticipantAsync(input);
        if (participant == null)
            return new(null, refusal);
        if (HandoutRefusal(participant) is { } blocked)
            return new(null, blocked);

        var review = await ReviewAsync(participant);
        return review.Items.Count == 0
            ? new(null, Refused("noWear", "The participant hasn't ordered wear", participant.Id))
            : new(review, null);
    }

    private async Task<HandoutOutcome<T>> ChangeAsync<T>(
        string? input,
        bool received,
        string? expectedRevision,
        Func<ParticipantHandoutFact, Task<T>> result, string? userId,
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
                return new(default, refusal);
            participantId = participant.Id;
            if (received && HandoutRefusal(participant) is { } blocked)
                return new(default, blocked);

            if (expectedRevision != null &&
                !string.Equals((await ReviewAsync(participant)).Revision, expectedRevision, StringComparison.Ordinal))
                return new(default, Changed(participantId));

            var orders = await db.ParticipantWearOrders
                .Where(o => o.ParticipantId == participant.Id)
                .OrderBy(o => o.Id)
                .ToListAsync();
            if (orders.Count == 0)
                return new(default, Refused("noWear", "The participant hasn't ordered wear", participant.Id));

            // Preserve the all-or-nothing handoff. A partly handed out order needs separate resolution, not
            // an accidental second handout or a rollback of goods distributed by another volunteer.
            if (received && orders.Any(o => o.IsReceived))
                return new(default, Refused("alreadyReceived", "Some of the participant's wear is already handed out", participant.Id));
            if (!received && orders.Any(o => !o.IsReceived))
                return new(default, Refused("notReceived", "Not all of the participant's wear is handed out", participant.Id));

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
                userId
            );
            return new(response, null);
        }
        catch (Exception exception) when (IsConcurrentChange(exception))
        {
            return new(default, Changed(participantId));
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

    private static HandoutRefusalFact Changed(int? participantId) => new(HandoutRefusalKind.Blocked, "The wear order changed; review it again", "reviewChanged", participantId);

    private static HandoutRefusalFact? HandoutRefusal(ParticipantHandoutFact participant)
    {
        if (participant.IsAnnulled)
            return Refused("annulled", "The participant is annulled", participant.Id);
        if (!participant.IsCheckedIn)
            return Refused("notCheckedIn", "The participant isn't checked in", participant.Id);
        return null;
    }

    private async Task<WearHandoutReviewDto> ReviewAsync(ParticipantHandoutFact participant)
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
            participant.Name,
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

    // Resolve the participant id from the desk input or a scanned badge.
    private async Task<(ParticipantHandoutFact? Participant, HandoutRefusalFact? Refusal)> FindParticipantAsync(
        string? input, int? reviewedParticipantId = null
    )
    {
        input = input?.Trim();
        // The previous system: "bruger id mangler" (PHP's empty(), so "0" too)
        if (reviewedParticipantId == null && (string.IsNullOrEmpty(input) || input == "0"))
            return (null, new HandoutRefusalFact(HandoutRefusalKind.Invalid, "The participant id is missing", "noInput", null));

        var id = reviewedParticipantId ?? ParticipantBadge.ParticipantIdOf(input!, CopenhagenNow().Year);
        var participant =
            id == null ? null : await eligibility.ReadHandoutIdentityAsync(id.Value, default);
        // The previous system: "ingen bruger med det id"
        if (participant == null)
            return (null, new HandoutRefusalFact(HandoutRefusalKind.Missing, "No participant has that id", "notFound", null));

        return (participant, null);
    }

    private async Task<WearHandoutResultDto> ResultAsync(ParticipantHandoutFact participant)
    {
        var orders = await WearOrderLoader.LoadAsync(
            db.ParticipantWearOrders.Where(o => o.ParticipantId == participant.Id)
        );
        return new WearHandoutResultDto(
            participant.Id,
            participant.Name,
            participant.CategoryName,
            orders.Select(o => new WearHandoutItemDto(o.Name, o.Amount, o.Size)).ToList()
        );
    }

    private static HandoutRefusalFact Refused(string reason, string message, int participantId) =>
        new(HandoutRefusalKind.Blocked, message, reason, participantId);

    private static DateTime CopenhagenNow() =>
        TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, "Europe/Copenhagen");

}
