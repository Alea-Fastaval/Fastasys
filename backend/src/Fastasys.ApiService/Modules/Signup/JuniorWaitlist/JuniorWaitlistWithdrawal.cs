using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fastasys.ApiService.Contracts;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.ApiService.Modules.Signup.Contracts;
using Fastasys.ApiService.Modules.Signup.Evaluation;
using Fastasys.ApiService.Modules.Signup.Forms;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.ReadProjections.Payments;
using Fastasys.ApiService.ReadProjections.Signup;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Fastasys.ApiService.Modules.Signup.JuniorWaitlist;

public sealed record JuniorWithdrawalReview(int ParticipantId, int? SubmissionId, DateTime UpdatedAt,
    int? ReserveTicketId, string? ReserveTicketName, int AcceptedTicketId, string AcceptedTicketName,
    decimal? OfferTotal, int Paid, int Occupied, int Places, string? UnavailableReason);

public sealed record JuniorWithdrawalResult(string? Reason, JuniorPlaceOffer? Withdrawal = null);

// Staff explicitly returns a still-unpaid, identifiable manual offer to the waitlist. This is not
// registration cancellation, a payment reversal, an automatic promotion or a new email event.
public sealed class JuniorWaitlistWithdrawal(FastasysDbContext db, IPaymentPriceFacts prices, ITicketAssignmentWrites tickets,
    IParticipantCoreWrites participants, ISignupSubmissionStore submissions, ISignupConfirmationDispatch dispatch,
    IParticipantCheckoutQueue checkout, TimeProvider clock, ILogger<JuniorWaitlistWithdrawal> logger)
{
    public async Task<JuniorWithdrawalReview?> ReviewAsync(int participantId, CancellationToken ct)
    {
        var participant = await db.Participants.AsNoTracking().SingleOrDefaultAsync(p => p.Id == participantId, ct);
        if (participant is null || participant.IsAnnulled || participant.CheckedInAt != null) return null;
        var admission = await db.ParticipantTickets.AsNoTracking()
            .Where(t => t.ParticipantId == participantId && (t.TicketType.Kind == TicketKind.Junior || t.TicketType.Kind == TicketKind.JuniorReserve))
            .Select(t => t.TicketType).ToListAsync(ct);
        if (ParticipantCheckoutEligibility.Classify(participant.CategoryId, admission.Select(t => t.Kind)) != ParticipantAdmissionStatus.JuniorAccepted
            || !await HasOfferHistoryAsync(db, participantId, ct)) return null;
        var accepted = admission.Single(t => t.Kind == TicketKind.Junior);
        var latest = await LatestAsync(participantId, ct);
        var definition = await db.SignupConfigModules.AsNoTracking().Where(m => m.Key == SignupPublicContent.MainConfigKey)
            .Select(m => m.Definition).SingleOrDefaultAsync(ct);
        var config = definition is null ? new JsonObject() : SignupFormJson.ParseConfig(definition);
        var reservePlaces = SignupPublicContent.NumberOf(config["max_junior_reserve"]);
        var capacity = await JuniorCapacityFacts.ReadAsync(db, ct);
        var types = await db.TicketTypes.AsNoTracking().Where(t => t.Kind == TicketKind.JuniorReserve && t.IsOfferedInSignup).Take(2).ToListAsync(ct);
        var reserve = types.Count == 1 && types[0].Price == 0 ? types[0] : null;
        var actual = (await prices.ReadAsync(participant.Id, participant.OriginalPrice ?? 0, participant.FinancialSupport,
            participant.OrganizerAreaId, participant.GameActivityId, ct)).SignupTotal;
        decimal? total = reserve is null ? null : actual - accepted.Price + reserve.Price;

        var reason = reserve is null || reservePlaces <= 0 ? "configurationUnavailable"
            : capacity.Reserve >= reservePlaces ? "reserveFull"
            : participant.AmountPaid != 0 ? "paymentHistory"
            : await JuniorWithdrawalFacts.FulfilledAsync(db, participantId, ct) ? "fulfilled"
            : await OfferReasonAsync(participant, latest, actual, total, ct);
        return new(participant.Id, latest?.Id, participant.UpdatedAt, reserve?.Id, reserve?.Name, accepted.Id, accepted.Name,
            total, participant.AmountPaid, capacity.Reserve, reservePlaces, reason);
    }

    public async Task<JuniorWithdrawalResult> WithdrawAsync(int participantId, int actor, JuniorOfferRequest request, CancellationToken ct)
    {
        if (!db.Database.IsNpgsql()) return new("configurationUnavailable");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Same order as the manual offer and signup quota policy; no provider call in this transaction.
        await JuniorCapacityFacts.LockAsync(db, ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM participants WHERE \"Id\" = {participantId} FOR UPDATE", ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM signup_config_modules WHERE \"Key\" = {SignupPublicContent.MainConfigKey} FOR SHARE", ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM ticket_types WHERE \"Kind\" IN ({nameof(TicketKind.Junior)}, {nameof(TicketKind.JuniorReserve)}) FOR SHARE", ct);
        // A staff order replacement may hold child rows while inserting new rows that require
        // the participant FK. Never wait for those rows under the participant lock: refuse and refresh.
        var wearIds = await db.ParticipantWearOrders.AsNoTracking().Where(w => w.ParticipantId == participantId)
            .Select(w => w.Id).ToListAsync(ct);
        var lockedWear = await db.ParticipantWearOrders.FromSqlInterpolated($"SELECT * FROM participant_wear_orders WHERE \"ParticipantId\" = {participantId} FOR SHARE SKIP LOCKED")
            .AsNoTracking().ToListAsync(ct);
        if (!wearIds.ToHashSet().SetEquals(lockedWear.Select(w => w.Id))) return new("changed");
        var foodKeys = await db.ParticipantFoods.AsNoTracking().Where(f => f.ParticipantId == participantId)
            .Select(f => new { f.FoodTypeId, f.Date }).ToListAsync(ct);
        var lockedFood = await db.ParticipantFoods.FromSqlInterpolated($"SELECT * FROM \"ParticipantFoods\" WHERE \"ParticipantId\" = {participantId} FOR UPDATE SKIP LOCKED")
            .AsNoTracking().ToListAsync(ct);
        if (!foodKeys.ToHashSet().SetEquals(lockedFood.Select(f => new { f.FoodTypeId, f.Date }))) return new("changed");
        var review = await ReviewAsync(participantId, ct);
        if (review is null) return new("notOffered");
        if (review.SubmissionId != request.ExpectedSubmissionId || review.UpdatedAt != request.ExpectedUpdatedAt
            || review.ReserveTicketId != request.ExpectedReserveTicketId || review.AcceptedTicketId != request.ExpectedAcceptedTicketId
            || review.OfferTotal != request.ExpectedTotal || review.Paid != request.ExpectedPaid)
            return new("changed");
        if (review.UnavailableReason is { } unavailable) return new(unavailable);

        var participant = await db.Participants.AsNoTracking().SingleAsync(p => p.Id == participantId, ct);
        var latest = (await LatestAsync(participantId, ct))!;
        var now = clock.GetUtcNow().UtcDateTime;
        if (latest.ConfirmedAt > now) return new("changed");
        var transaction = tx.GetDbTransaction();
        // Nonblocking fence: worker and verified finance closure cannot run provider preparation
        // while we withdraw. All queued jobs and offer mail are rechecked under the same transaction.
        if (await checkout.StopForWithdrawalAsync(participantId, latest.Id, transaction, ct) is { } paymentReason)
            return new(paymentReason);
        if (!await dispatch.SuppressUnsentOfferAsync(latest.Id, transaction, ct)) return new("offerMailUncertain");

        await tickets.ReplaceReviewedAsync(participantId, [review.AcceptedTicketId], [review.ReserveTicketId!.Value], transaction, ct);
        await participants.ConfirmSignupAsync(participantId,
            new Dictionary<string, object?> { [nameof(Participant.UpdatedAt)] = now }, participant.AmountPaid,
            participant.CheckedInAt, transaction, ct);
        // Preserve the actual participant, all other orders and the immutable offer history. The new
        // canonical revision invalidates old payment capabilities, and allows a later fresh staff offer.
        var revision = new SignupSubmissionData
        {
            Token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(SignupSubmissionData.TokenLength / 2)),
            Data = JsonSerializer.Serialize(new
            {
                practical = new { email = SignupRecipientFacts.AuthorizedRecipient(participant, latest) },
                juniorWithdrawal = new { previousSubmissionId = latest.Id }
            }),
            Language = latest.Language,
            ParticipantId = participantId,
            CreatedAt = now,
            ReviewedTotal = review.OfferTotal!.Value,
            ReviewedPaid = participant.AmountPaid,
        };
        revision.Id = await submissions.CreateAsync(revision, ct, transaction);
        revision.ConfirmedAt = now;
        await submissions.ConfirmAsync(revision, null, transaction, ct);
        db.AuditEntries.Add(new AuditEntry
        {
            OccurredAtUtc = now,
            ActorUserId = actor,
            TargetType = "participant",
            TargetId = participantId.ToString(CultureInfo.InvariantCulture),
            Action = "juniorWithdraw",
            ChangedFields = ["juniorAdmission"],
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        logger.LogInformation("Junior place offer withdrawn for participant {ParticipantId} by staff {UserId} in signup revision {SubmissionId}",
            participantId, actor, revision.Id);
        return new(null, new(participantId, revision.Id, revision.ReviewedTotal!.Value, participant.AmountPaid));
    }

    private async Task<string?> OfferReasonAsync(Participant participant, SignupSubmission? latest, decimal actual, decimal? total, CancellationToken ct)
    {
        // Only the canonical latest revision with the authoritative offer outbox intent. A subsequent
        // participant edit is not itself an offer and must be reconciled by staff, never guessed from JSON.
        if (latest is null || total is null or < 0 || latest.ReviewedTotal != actual || latest.ReviewedPaid != 0
            || actual <= 0 || SignupRecipientFacts.AuthorizedRecipient(participant, latest) is null
            || !await db.SignupConfirmationMailIntents.AsNoTracking().AnyAsync(m => m.SignupSubmissionId == latest.Id
                && m.Kind == SignupConfirmationMailKind.JuniorOffer, ct)
            || PreviousOfferSubmission(latest.Data) is not int previousId)
            return "offerChanged";
        var prior = await db.SignupSubmissions.AsNoTracking().SingleOrDefaultAsync(s => s.Id == previousId
            && s.ParticipantId == participant.Id && s.ConfirmedAt != null && s.Id < latest.Id, ct);
        if (prior is null || prior.ReviewedTotal != total || prior.ReviewedPaid != 0) return "offerChanged";

        var paymentReason = await checkout.WithdrawalBlockAsync(participant.Id, latest.Id, ct);
        if (paymentReason is not null) return paymentReason;
        var mail = await dispatch.ReadStatusAsync(latest.Id, ct);
        return mail?.State is SignupConfirmationMailState.Queued or SignupConfirmationMailState.Sent ? null : "offerMailUncertain";
    }

    internal static Task<bool> HasOfferHistoryAsync(FastasysDbContext db, int participantId, CancellationToken ct) =>
        db.SignupConfirmationMailIntents.AsNoTracking().AnyAsync(m => m.Kind == SignupConfirmationMailKind.JuniorOffer
            && m.SignupSubmission.ParticipantId == participantId && m.SignupSubmission.ConfirmedAt != null, ct);

    private Task<SignupSubmission?> LatestAsync(int participantId, CancellationToken ct) => db.SignupSubmissions.AsNoTracking()
        .Where(s => s.ParticipantId == participantId && s.ConfirmedAt != null)
        .OrderByDescending(s => s.ConfirmedAt).ThenByDescending(s => s.Id).FirstOrDefaultAsync(ct);

    private static int? PreviousOfferSubmission(string data)
    {
        try
        {
            return JsonNode.Parse(data)?["juniorOffer"]?["previousSubmissionId"] is JsonValue value
                && value.TryGetValue<int>(out var id) ? id : null;
        }
        catch (JsonException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

}
