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
using Fastasys.ApiService.Modules.Signup.Public;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.ReadProjections.Payments;
using Fastasys.ApiService.Modules.Payments.Contracts;

namespace Fastasys.ApiService.Modules.Signup.Load;

public sealed class LoadSignup(SignupStatusReader statusReader, TimeProvider clock, SignupIdentity identity,
    SignupParticipantSnapshot participants, SignupEvaluation evaluation, ILogger<SignupController> logger,
    SignupQuoteAccess? quoteAccess = null, FastasysDbContext? db = null, ParticipantCheckoutFacts? checkout = null, IPublicPaymentLinkIssuer? links = null,
    SignupParticipantAccess? access = null)
{
    /// <summary>
    /// The previous system api/signup/load: the participant's signup as the form's values, to fill in the form for an edit, found
    /// by their number or e-mail address and password. It works while the signup is closed too (it only reads). B13:
    /// what can't be loaded is a warning, not an error. The previous system compared the password loosely in plain text, with no
    /// limit (S1).
    /// </summary>
    public async Task<SignupOperationResult<SignupLoadResponseDto>> Load(SignupLoadRequestDto request, string address, CancellationToken ct)
    {
        var id = SignupEngine.TextOf(request.Id)?.Trim();
        var now = clock.GetUtcNow().UtcDateTime;
        SignupIdentityResult verified;
        SignupParticipantAccess.Session? accessSession = null;
        if (request.AccessSession is not null)
        {
            if (request.Password is not null || !string.IsNullOrEmpty(id) || access is null
                || await access.ValidateAsync(request.AccessSession, null, null, ct) is not { } session)
                return SignupResponses.LoadRefused(SignupOperationStatus.Invalid, "wrong_info");
            accessSession = session;
            verified = new(null, SignupOperationStatus.Success, session.ParticipantId) { CredentialVersion = session.CredentialVersion };
        }
        else
        {
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(request.Password))
                return new(SignupOperationStatus.Invalid, Message: "A load needs id (the participant's number or e-mail) and password");
            verified = await identity.CheckLoadPasswordAsync(id, request.Password, now, address, ct);
        }
        var (refusal, status, found) = verified;
        if (found == null) return SignupResponses.LoadRefused(status, refusal!);
        var participant = await participants.ReadAsync(found.Value, false, ct);
        if (verified.CredentialVersion is not { } version || !ParticipantCodeRecoverySecurity.Equal(version, ParticipantCodeRecoverySecurity.Version(participant)))
            return SignupResponses.LoadRefused(SignupOperationStatus.Invalid, "wrong_info");
        // The previous system counted the priorities of the English texts
        var context = await evaluation.ReadContextAsync(await statusReader.ReadAsync(ct), "en", participant.Id, now, ct);
        var prefill = SignupPrefill.Build(participant, context);
        logger.LogInformation("Signup of participant {ParticipantId} loaded", participant.Id);

        string? paymentLink = null;
        if (db is not null && checkout is not null && links?.IsHostedEnabled == true)
        {
            var submissionId = await db.SignupSubmissions.AsNoTracking().Where(s => s.ParticipantId == participant.Id && s.ConfirmedAt != null)
                .OrderByDescending(s => s.ConfirmedAt).ThenByDescending(s => s.Id).Select(s => (int?)s.Id).FirstOrDefaultAsync(ct);
            if (submissionId is { } submission && await checkout.ReadAsync(participant.Id, submission, ct) is { Amount: > 0 } view
                && ParticipantCodeRecoverySecurity.Equal(version, ParticipantCodeRecoverySecurity.Version(view.Participant)))
                paymentLink = links.Issue(new PaymentLinkSubject(participant.Id, submission, view.Submission.ParticipantId,
                    view.Participant.PasswordHash, true, view.Participant.IsAnnulled, view.Participant.CheckedInAt != null, true));
        }

        if (accessSession is not null && await access!.ValidateAsync(request.AccessSession, participant.Id, null, ct) is null)
            return SignupResponses.LoadRefused(SignupOperationStatus.Invalid, "wrong_info");
        var registrationLink = accessSession is null && access is not null
            ? await access.IssueAsync(participant.Id, version, ct) : null;

        return new(SignupOperationStatus.Success,
            new SignupLoadResponseDto(
                participant.Id,
                prefill.Signup,
                prefill.Warnings,
                [],
                quoteAccess?.Issue(participant, accessSession == null ? null : request.AccessSession),
                paymentLink,
                context.RetainedFoods.Select(food => new SignupRetainedFoodDto(food.Order.FoodTypeId, DateOnly.FromDateTime(food.Order.Date),
                    food.Order.MealPeriod, new SignupTexts { Danish = food.NameDanish, English = food.NameEnglish }, food.Order.Quantity, food.Order.Price)).ToArray(),
                context.JuniorGroups.Values.Where(group => group.OwnAssigned).Select(group => group.Id).ToArray(),
                registrationLink
            )
        );
    }

}
