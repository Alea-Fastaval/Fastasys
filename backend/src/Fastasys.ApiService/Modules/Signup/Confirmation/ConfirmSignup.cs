using Fastasys.ApiService.Modules.Signup.Contracts;
using Microsoft.EntityFrameworkCore.Storage;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Signup.Evaluation;
using Fastasys.ApiService.Modules.Signup.Forms;
using Fastasys.ApiService.Modules.Signup.Settings;
using Fastasys.ApiService.ReadProjections.Signup;
using Fastasys.ApiService.ReadProjections.Payments;
using Fastasys.ApiService.Services;
using Fastasys.ApiService.Workflows.Signup;
using Microsoft.EntityFrameworkCore;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Communications.Contracts;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.ApiService.Modules.Signup.Public;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Modules.Wear.Contracts;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Modules.Signup.Confirmation;

public sealed class ConfirmSignup(FastasysDbContext db, ISignupSubmissionStore submissions, SignupStatusReader statusReader, TimeProvider clock,
    SignupIdentity identity, SignupParticipantSnapshot participants, SignupEvaluation evaluation,
    IActivitySignupFacts activityFacts, IActivityWishWrites activityWishes, IHeroSignupWrites heroWrites,
    ITicketAssignmentWrites ticketWrites, IFoodSignupWrites foodWrites, IWearSignupWrites wearWrites,
    IEmailTemplateAvailability templates, ILogger<SignupController> logger, IOptions<SignupConfirmationMailOptions>? confirmationMail = null, IPublicPaymentLinkIssuer? paymentLinks = null, IParticipantCheckoutQueue? checkoutQueue = null, SignupConfirmationCapture? mailCapture = null,
    SignupParticipantAccess? access = null)
{
    /// <summary>
    /// The previous system api/signup/confirm: applies a submitted signup, to a new participant or (with info) the participant who
    /// submitted their edit, and returns the participant's number and a new participant's password. It runs the signup
    /// again, since things may have changed since the submit, and writes everything in one transaction or nothing (B1:
    /// The previous system wrote as it went and left an empty participant behind on errors). A token is confirmed once (agreed
    /// 2026-12-07; the previous system made a second participant). Can optionally record a held, non-sendable mail intent.
    /// </summary>
    public async Task<SignupOperationResult<SignupConfirmResponseDto>> Confirm(
        SignupConfirmRequestDto request,
        string address, CancellationToken ct, bool requirePublicRelease
    )
    {
        if (string.IsNullOrEmpty(request.Token))
        {
            return new(SignupOperationStatus.Invalid, Message: "A confirm needs the token from submit");
        }

        var status = await statusReader.ReadAsync(ct);
        if (!status.IsSignupOpen || (requirePublicRelease && !status.PublicSignupReleased))
        {
            return SignupResponses.ConfirmRefused(SignupOperationStatus.Forbidden, "signup_closed");
        }

        if (request.Info is not null && (status.SignupEnd is null || status.IsLateSignup))
            return SignupResponses.ConfirmRefused(SignupOperationStatus.Forbidden, "signup_edit_closed");

        var now = clock.GetUtcNow().UtcDateTime;
        string? credentialVersion = null;
        if (request.Info != null)
        {
            var verified = await identity.CheckPasswordAsync(request.Info, now, address, ct);
            var (refusal, refusalStatus, found) = verified;
            credentialVersion = verified.CredentialVersion;
            if (found == null)
            {
                return SignupResponses.ConfirmRefused(refusalStatus, refusal!);
            }
        }

        await using var transaction = db.Database.IsNpgsql() ? await db.Database.BeginTransactionAsync(ct) : null;
        // Calendar and release writers take the exclusive counterpart, before touching their rows.
        // Acquire the shared lock before any submission, quota, activity or participant locks.
        await SignupReleaseLock.SharedAsync(db, ct);

        // Two confirms of the same token wait for each other in the owning context.
        var submission = await submissions.ReadLockedAsync(request.Token, transaction?.GetDbTransaction(), ct);
        if (submission == null)
        {
            return SignupResponses.ConfirmRefused(SignupOperationStatus.Missing, "unknown_token");
        }
        if (submission.ConfirmedAt != null)
        {
            return SignupResponses.ConfirmRefused(SignupOperationStatus.Conflict, "already_confirmed");
        }

        // A new participant's signup is confirmed without info, an edit with the participant who submitted it
        if (submission.ParticipantId != request.Info?.Id)
        {
            return SignupResponses.ConfirmRefused(SignupOperationStatus.Invalid, "wrong_info");
        }

        var signup = JsonNode.Parse(submission.Data)!.AsObject();

        // The Junior limit counts committed participants across all submissions. A token lock only
        // serializes one submission. Keep the shared quota lock until commit so an independent
        // confirmation re-reads the count and price after any preceding signup succeeds.
        // All edits participate because changing category can also release a Junior place.
        if (db.Database.IsNpgsql() && (submission.ParticipantId != null || RequestsJunior(signup)))
            await JuniorCapacityFacts.LockAsync(db, ct);

        // Lock real runs and all candidate members of requested/previous Junior groups before
        // the participant lock. A group removed from the form must be serialized as well.
        var existingGroupIds = submission.ParticipantId is { } ownId
            ? await db.JuniorSignupGroupWishes.AsNoTracking().Where(wish => wish.ParticipantId == ownId)
                .Select(wish => wish.GroupId).Distinct().ToArrayAsync(ct) : [];
        if (!await activityFacts.LockSignupChoicesAsync(ChoiceIdsOf(signup, "activity:"),
            ChoiceIdsOf(signup, "activity-group:").Concat(existingGroupIds), ct))
            return SignupResponses.ConfirmRefused(SignupOperationStatus.Conflict, "review_required");

        var isEdit = submission.ParticipantId != null;
        if (transaction is not null)
        {
            var foodChoices = FoodChoicesOf(signup).ToArray();
            var lockedOrders = await foodWrites.LockForReviewAsync(submission.ParticipantId,
                foodChoices.Select(choice => choice.Type).Distinct().ToArray(),
                foodChoices.Select(choice => choice.Serving).Distinct().ToArray(), transaction.GetDbTransaction(), ct);
            if (lockedOrders is null)
                return SignupResponses.ConfirmRefused(SignupOperationStatus.Conflict, "review_required");
            if (isEdit)
            {
                // Do not wait on a participant locked by deletion or another staff mutation: deletion
                // may need the submission/activity locks this transaction already holds.
                var lockedParticipant = await db.Database.SqlQuery<int>($"""SELECT "Id" AS "Value" FROM participants WHERE "Id" = {submission.ParticipantId!.Value} FOR UPDATE SKIP LOCKED""").ToListAsync(ct);
                if (lockedParticipant.Count == 0)
                    return await db.Participants.AsNoTracking().AnyAsync(row => row.Id == submission.ParticipantId.Value, ct)
                        ? SignupResponses.ConfirmRefused(SignupOperationStatus.Conflict, "review_required")
                        : SignupResponses.ConfirmRefused(SignupOperationStatus.Invalid, "wrong_info");
                if (!await foodWrites.ReviewOrdersStillLockedAsync(submission.ParticipantId.Value, lockedOrders, transaction.GetDbTransaction(), ct))
                    return SignupResponses.ConfirmRefused(SignupOperationStatus.Conflict, "review_required");
            }
        }
        if (transaction is not null && !await wearWrites.LockForReviewAsync(submission.ParticipantId, WearTypeIdsOf(signup), transaction.GetDbTransaction(), ct))
            return SignupResponses.ConfirmRefused(SignupOperationStatus.Conflict, "review_required");
        var participant = isEdit
            ? await participants.ReadAsync(submission.ParticipantId!.Value, true, ct)
            : new Participant();
        if (isEdit && !participant.JuniorGroupWishes.Select(wish => wish.GroupId).Distinct().ToHashSet().SetEquals(existingGroupIds))
            return SignupResponses.ConfirmRefused(SignupOperationStatus.Conflict, "review_required");
        if (isEdit && (credentialVersion is null || !ParticipantCodeRecoverySecurity.Equal(credentialVersion, ParticipantCodeRecoverySecurity.Version(participant))))
            return SignupResponses.ConfirmRefused(SignupOperationStatus.Invalid, "wrong_info");
        if (request.Info?.AccessSession is { } session && (transaction is null || access is null
            || await access.ValidateAsync(session, participant.Id, transaction.GetDbTransaction(), ct) is null))
            return SignupResponses.ConfirmRefused(SignupOperationStatus.Invalid, "wrong_info");
        // The participant lock serializes independent edit tokens, including manual Junior offers.
        // An older review must never overwrite a newly confirmed same-price registration.
        if (submission.ReviewedContext is null)
            return SignupResponses.ConfirmRefused(SignupOperationStatus.Conflict, "review_required");
        var snapshot = await statusReader.ReadReviewSnapshotAsync(submission.ParticipantId, ct);
        status = snapshot.Status;
        if (!status.IsSignupOpen || (requirePublicRelease && !status.PublicSignupReleased))
            return SignupResponses.ConfirmRefused(SignupOperationStatus.Forbidden, "signup_closed");
        if (isEdit && (status.SignupEnd is null || status.IsLateSignup))
            return SignupResponses.ConfirmRefused(SignupOperationStatus.Forbidden, "signup_edit_closed");
        if (submission.ReviewedContext != snapshot.Context)
            return SignupResponses.ConfirmRefused(SignupOperationStatus.Conflict, "signup_changed");

        now = clock.GetUtcNow().UtcDateTime;
        var context = await evaluation.ReadContextAsync(status, submission.Language, isEdit ? participant.Id : null, now, ct);
        if (isEdit)
        {
            context = SignupPrefill.ForEdit(context, participant);
        }

        context = await evaluation.WithJuniorReductionEligibilityAsync(signup, context, participant, ct);
        var outcome = SignupEngine.Apply(signup, context, participant);
        var result = SignupEvaluation.ResultFor(participant, outcome, context);
        if (outcome.HasErrors)
        {
            // Nothing is written: the transaction is rolled back and the changed participant isn't saved
            return new(SignupOperationStatus.Invalid, new SignupConfirmResponseDto(result, null));
        }

        var reviewError =
            ReviewedPriceRules.Refusal(submission.ReviewedTotal, submission.ReviewedPaid, result.Total, result.Paid);
        if (reviewError != null)
        {
            // Do not consume the token, change the recorded quote, or write any participant data. The client
            // must submit a fresh review and show it to the participant before an explicit confirmation.
            var errors = new JsonObject { ["confirm"] = new JsonArray { new JsonObject { ["type"] = reviewError } } };
            return new(SignupOperationStatus.Conflict, new SignupConfirmResponseDto(result with { Errors = errors }, null));
        }

        // A date boundary can pass while validation runs, even though its configured values are locked.
        if (status != await statusReader.ReadAsync(ct))
            return SignupResponses.ConfirmRefused(SignupOperationStatus.Conflict, "signup_changed");

        if (request.Info?.AccessSession is { } currentSession && (transaction is null || access is null
            || await access.ValidateAsync(currentSession, participant.Id, transaction.GetDbTransaction(), ct) is null))
            return SignupResponses.ConfirmRefused(SignupOperationStatus.Invalid, "wrong_info");

        var plan = outcome.Plan;
        var preparedTicketIds = plan.TicketTypeIds.Concat(plan.KeptTicketTypeIds).ToHashSet();
        var checkoutEligible = ParticipantCheckoutEligibility.Allows(participant.CategoryId,
            context.Tickets.Concat(context.OwnTickets).DistinctBy(ticket => ticket.Id)
                .Where(ticket => preparedTicketIds.Contains(ticket.Id)).Select(ticket => ticket.Kind));
        participant.SignedUpAt = now;
        participant.UpdatedAt = now;
        participant.OriginalPrice = plan.OriginalPrice;
        if (plan.GdprAccepted) participant.GdprAcceptedAt = now;
        if (plan.KnowsFastavalFrom is int source) participant.KnowsFastavalFrom = source;
        string? password = null;
        if (!isEdit)
        {
            password = await participants.InsertAsync(participant, now, transaction?.GetDbTransaction(), ct);
        }
        else
        {
            await participants.SaveConfirmedAsync(participant, transaction?.GetDbTransaction(), ct);
        }

        try
        {
            await SignupConfirmation.ApplyAsync(activityWishes, heroWrites, ticketWrites, foodWrites, wearWrites, participant, outcome, context, transaction?.GetDbTransaction(), ct);
        }
        catch (DbUpdateConcurrencyException) when (transaction is not null)
        {
            return SignupResponses.ConfirmRefused(SignupOperationStatus.Conflict, "review_required");
        }
        submission.ConfirmedAt = now;
        submission.ParticipantId = participant.Id;
        var intent = SignupConfirmationMail.Prepare(
            confirmationMail?.Value,
            templates,
            submission,
            participant,
            outcome.Plan,
            context,
            isEdit,
            queueDelivery: mailCapture?.Enabled == true
        );
        if (intent?.State == SignupConfirmationMailState.Queued)
            intent = await mailCapture!.ProtectAsync(intent, participant, status, result, ct);
        await submissions.ConfirmAsync(submission, intent, transaction?.GetDbTransaction(), ct);
        // Durable queue insertion commits with the confirmed signup, never with an external provider call.
        var hostedQueued = checkoutQueue?.Enabled == true && paymentLinks?.IsHostedEnabled == true
            && result.Total > result.Paid && !participant.IsAnnulled && participant.CheckedInAt is null
            && checkoutEligible;
        if (hostedQueued)
            await checkoutQueue!.EnqueueAsync(participant.Id, submission.Id, transaction?.GetDbTransaction(), ct);
        await db.SaveChangesAsync(ct);
        if (transaction != null)
        {
            await transaction.CommitAsync(ct);
            await transaction.DisposeAsync();
        }

        logger.LogInformation(
            "Signup submission {SubmissionId} confirmed for participant {ParticipantId} ({Kind})",
            submission.Id,
            participant.Id,
            isEdit ? "edit" : "new"
        );

        // Payment capability is issued only after the successful confirmation commit.
        var paymentLink = result.Total > result.Paid && (paymentLinks?.IsHostedEnabled != true || hostedQueued) ? paymentLinks?.Issue(new PaymentLinkSubject(
            participant.Id, submission.Id, submission.ParticipantId, participant.PasswordHash,
            submission.ConfirmedAt != null, participant.IsAnnulled, participant.CheckedInAt != null,
            checkoutEligible)) : null;
        var registrationLink = access is null || request.Info?.AccessSession is not null ? null
            : await access.IssueAsync(participant.Id, ParticipantCodeRecoverySecurity.Version(participant), ct);
        return new(SignupOperationStatus.Success, new SignupConfirmResponseDto(result,
            new SignupInfoDto { Id = participant.Id, Password = password }, paymentLink,
            paymentLink != null && paymentLinks?.IsSimulationEnabled == true, intent?.State == SignupConfirmationMailState.Queued, registrationLink));
    }

    private static int[] WearTypeIdsOf(JsonObject signup) => signup.Select(page => page.Value).OfType<JsonObject>()
        .SelectMany(page => page["wear_orders"] is JsonArray orders ? orders.OfType<JsonObject>() : [])
        .Select(order => int.TryParse(SignupEngine.TextOf(order["wear_id"]), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0)
        .Where(id => id > 0).Distinct().Order().ToArray();

    private static bool RequestsJunior(JsonObject signup) =>
        signup.Select(page => page.Value).OfType<JsonObject>().Any(page =>
            page["participant"] is JsonValue choice && choice.TryGetValue<string>(out var value) &&
            SignupEngine.CategoryByValue.TryGetValue(value, out var category) && category == ParticipantCategory.JuniorId);

    private static IEnumerable<(int Serving, int Type)> FoodChoicesOf(JsonObject signup)
    {
        foreach (var page in signup.Select(entry => entry.Value).OfType<JsonObject>())
            foreach (var entry in page)
                if (entry.Key.StartsWith("food:", StringComparison.Ordinal)
                    && int.TryParse(entry.Key["food:".Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var serving) && serving > 0
                    && int.TryParse(SignupEngine.TextOf(entry.Value), NumberStyles.None, CultureInfo.InvariantCulture, out var type) && type > 0)
                    yield return (serving, type);
    }

    // The stable run or group keys to lock before evaluation.
    private static IEnumerable<int> ChoiceIdsOf(JsonObject signup, string prefix) =>
        signup
            .Select(page => page.Value)
            .OfType<JsonObject>()
            .SelectMany(page => page.Select(entry => entry.Key))
            .Where(key => key.StartsWith(prefix, StringComparison.Ordinal))
            .Select(key =>
                int.TryParse(key[prefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                    ? id
                    : 0
            )
            .Where(id => id > 0);

}
