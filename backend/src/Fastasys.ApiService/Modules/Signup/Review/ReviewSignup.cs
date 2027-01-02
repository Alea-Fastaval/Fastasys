using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Contracts;
using Fastasys.ApiService.Modules.Signup.Contracts;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Signup.Evaluation;
using Fastasys.ApiService.Modules.Signup.Forms;
using Fastasys.ApiService.Modules.Signup.Settings;
using Fastasys.ApiService.ReadProjections.Signup;
using Fastasys.ApiService.Services;
using Fastasys.ApiService.Workflows.Signup;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Fastasys.ApiService.Modules.Signup.Public;

namespace Fastasys.ApiService.Modules.Signup.Review;

public sealed class ReviewSignup(FastasysDbContext db, ISignupSubmissionStore submissions, SignupStatusReader statusReader, TimeProvider clock,
    SignupIdentity identity, SignupParticipantSnapshot participants, SignupEvaluation evaluation,
    ILogger<SignupController> logger, SignupQuoteAccess? quoteAccess = null, SignupParticipantAccess? access = null)
{
    public async Task<SignupOperationResult<SignupQuoteDto>> Quote(SignupQuoteRequestDto request, CancellationToken ct)
    {
        if (request.Signup == null || request.Lang is not ("da" or "en"))
            return new(SignupOperationStatus.Invalid, new SignupQuoteDto(null, null, "invalid"));

        var status = await statusReader.ReadAsync(ct);
        if (!status.IsSignupOpen)
            return new(SignupOperationStatus.Forbidden, new SignupQuoteDto(null, null, "signup_closed"));

        Participant? participant = null;
        if (request.QuoteAccess is { } quoteToken)
        {
            if (quoteAccess?.Read(quoteToken) is { } ticket)
            {
                participant = await participants.FindAsync(ticket.ParticipantId, false, ct);
                if (participant != null && (!quoteAccess.Matches(ticket, participant)
                    || (ticket.AccessSession is not null && (access is null || await access.ValidateAsync(ticket.AccessSession, participant.Id, null, ct) is null))))
                    participant = null;
            }

            // Do not distinguish a malformed token, an expired one, or a participant who no longer has access.
            if (participant == null)
                return new(SignupOperationStatus.Unauthorized, new SignupQuoteDto(null, null, "quote_access_expired"));
        }

        if (participant is not null && (status.SignupEnd is null || status.IsLateSignup))
            return new(SignupOperationStatus.Forbidden, new SignupQuoteDto(null, null, "signup_edit_closed"));

        var outcome = await evaluation.EvaluateAsync(
            request.Signup,
            request.Lang,
            status,
            participant,
            clock.GetUtcNow().UtcDateTime,
            ct
        );
        return new(SignupOperationStatus.Success,
            outcome.HasErrors
                ? new SignupQuoteDto(null, null, "incomplete")
                : new SignupQuoteDto(outcome.Result.Total, outcome.Result.Paid)
        );
    }

    /// <summary>
    /// The previous system api/signup/submit: a dry run of the signup, for a new participant or (with info) one who edits their
    /// signup. It returns the errors and the price breakdown; without errors the signup is stored and its token returned,
    /// to confirm it with. The previous system wrote every submit to a file, also one with errors; only a signup without errors is
    /// stored here, with a random token. While the signup is closed, nobody can submit (agreed 2026-12-06). The previous system's
    /// edit took the participant's number without the password; the password is checked here, since the dry run shows
    /// the participant's own tickets and prices.
    /// </summary>
    public async Task<SignupOperationResult<SignupSubmitResponseDto>> Submit(
        SignupSubmitRequestDto request,
        string address, CancellationToken ct, bool requirePublicRelease
    )
    {
        if (request.Signup == null || request.Language is not ("da" or "en"))
        {
            return new(SignupOperationStatus.Invalid, Message: "A signup needs signup ({page: {key: value}}) and lang (da or en)");
        }

        var status = await statusReader.ReadAsync(ct);
        if (!status.IsSignupOpen || (requirePublicRelease && !status.PublicSignupReleased))
        {
            return SignupResponses.Refused(SignupOperationStatus.Forbidden, "signup_closed", token: null);
        }

        if (request.Info is not null && (status.SignupEnd is null || status.IsLateSignup))
            return SignupResponses.Refused(SignupOperationStatus.Forbidden, "signup_edit_closed", token: null);

        var now = clock.GetUtcNow().UtcDateTime;
        int? participantId = null;
        string? credentialVersion = null;
        if (request.Info != null)
        {
            var verified = await identity.CheckPasswordAsync(request.Info, now, address, ct);
            var (refusal, refusalStatus, found) = verified;
            if (found == null)
            {
                return SignupResponses.Refused(refusalStatus, refusal!, token: null);
            }

            participantId = found.Value;
            credentialVersion = verified.CredentialVersion;
        }

        await using var transaction = db.Database.IsNpgsql() ? await db.Database.BeginTransactionAsync(ct) : null;
        await SignupReleaseLock.SharedAsync(db, ct);
        // The schedule/release cannot change underneath the evaluated or persisted review.
        var snapshot = await statusReader.ReadReviewSnapshotAsync(participantId, ct);
        status = snapshot.Status;
        if (!status.IsSignupOpen || (requirePublicRelease && !status.PublicSignupReleased))
            return SignupResponses.Refused(SignupOperationStatus.Forbidden, "signup_closed", token: null);
        if (participantId.HasValue && (status.SignupEnd is null || status.IsLateSignup))
            return SignupResponses.Refused(SignupOperationStatus.Forbidden, "signup_edit_closed", token: null);

        now = clock.GetUtcNow().UtcDateTime;
        Participant? participant = null;
        if (participantId is int id)
        {
            // An untracked copy: evaluating the form must not alter any stored participant.
            if (request.Info?.AccessSession is { } session)
            {
                if (transaction is null || access is null) return SignupResponses.Refused(SignupOperationStatus.Invalid, "wrong_info", token: null);
                var locked = await db.Database.SqlQuery<int>($"""SELECT "Id" AS "Value" FROM participants WHERE "Id" = {id} FOR UPDATE""").ToListAsync(ct);
                if (locked.Count != 1 || await access.ValidateAsync(session, id, transaction.GetDbTransaction(), ct) is null)
                    return SignupResponses.Refused(SignupOperationStatus.Invalid, "wrong_info", token: null);
            }
            participant = await participants.ReadAsync(id, false, ct);
            if (credentialVersion is not { } version || !ParticipantCodeRecoverySecurity.Equal(version, ParticipantCodeRecoverySecurity.Version(participant)))
                return SignupResponses.Refused(SignupOperationStatus.Invalid, "wrong_info", token: null);
        }

        var (result, hasErrors) = await evaluation.EvaluateAsync(
            request.Signup,
            request.Language,
            status,
            participant,
            now,
            ct
        );
        if (hasErrors)
        {
            return new(SignupOperationStatus.Invalid, new SignupSubmitResponseDto(result, null));
        }

        // The participant or release may have changed while we evaluated the review.
        if (snapshot != await statusReader.ReadReviewSnapshotAsync(participantId, ct))
            return SignupResponses.Refused(SignupOperationStatus.Conflict, "signup_changed", token: null);

        var submission = new SignupSubmissionData
        {
            Token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(SignupSubmissionData.TokenLength / 2)),
            Data = request.Signup.ToJsonString(SignupFormJson.Storage),
            ReviewedTotal = result.Total,
            ReviewedPaid = result.Paid,
            ReviewedContext = snapshot.Context,
            Language = request.Language,
            ParticipantId = participant?.Id,
            CreatedAt = now,
        };
        submission.Id = await submissions.CreateAsync(submission, ct, transaction?.GetDbTransaction());
        if (transaction is not null) await transaction.CommitAsync(ct);
        logger.LogInformation(
            "Signup submission {SubmissionId} stored for participant {ParticipantId}",
            submission.Id,
            submission.ParticipantId
        );

        return new(SignupOperationStatus.Success, new SignupSubmitResponseDto(result, submission.Token));
    }

}
