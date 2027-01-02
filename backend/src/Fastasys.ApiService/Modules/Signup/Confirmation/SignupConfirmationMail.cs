using Fastasys.ApiService.Modules.Signup.Contracts;
using Fastasys.ApiService.Contracts;
using Fastasys.ApiService.Modules.Communications.Contracts;
using Fastasys.ApiService.Modules.Signup.Evaluation;
using System.Net.Mail;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.ReadProjections.Payments;

namespace Fastasys.ApiService.Modules.Signup.Confirmation;

public sealed class SignupConfirmationMailOptions
{
    public const string Section = "SignupConfirmationMail";

    // Recording is opt-in. This is not a switch for sending email.
    public bool RecordOutbox { get; set; }
    public bool DispatchEnabled { get; set; }
    public bool ProductionApproved { get; set; }
    public bool IsolatedTestDeliveryConfirmed { get; set; }
    public string? PublicBaseUrl { get; set; }
    public string? RegistrationUrl { get; set; }
    public string? ContactEmail { get; set; }

    public bool AllowsDelivery(IHostEnvironment environment) => DispatchEnabled && (environment.IsProduction()
        ? ProductionApproved : IsolatedTestDeliveryConfirmed);

    public bool HasDeliveryConfiguration =>
        Origin(PublicBaseUrl) is not null && SafeHttps(RegistrationUrl) is not null
        && MailAddress.TryCreate(ContactEmail, out var address) && address.Address == ContactEmail;

    public static Uri? SafeHttps(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            && uri.IsDefaultPort && uri.UserInfo.Length == 0 ? uri : null;

    public static Uri? Origin(string? value) => SafeHttps(value) is { } uri
        && uri.AbsolutePath == "/" && uri.Query.Length == 0 && uri.Fragment.Length == 0 ? uri : null;
}

public static class SignupConfirmationMail
{
    public const string StandardTemplate = "signup-confirmation";
    public const string JuniorTemplate = "junior-signup-confirmation";
    public const string ReserveTemplate = "junior-reserve-confirmation";
    public const string JuniorOfferTemplate = "junior-place-offer";

    public static string? TemplateFor(int categoryId, IEnumerable<TicketKind> tickets) =>
        ParticipantCheckoutEligibility.Classify(categoryId, tickets) switch
        {
            ParticipantAdmissionStatus.Standard => StandardTemplate,
            ParticipantAdmissionStatus.JuniorAccepted => JuniorTemplate,
            ParticipantAdmissionStatus.JuniorReserve => ReserveTemplate,
            _ => null,
        };

    public static string? TemplateFor(Participant participant, SignupEngine.Plan plan, SignupEngine.Context context)
    {
        var ids = plan.TicketTypeIds.Concat(plan.KeptTicketTypeIds).ToHashSet();
        return TemplateFor(participant.CategoryId, context.Tickets.Concat(context.OwnTickets).DistinctBy(ticket => ticket.Id)
            .Where(ticket => ids.Contains(ticket.Id)).Select(ticket => ticket.Kind));
    }

    /// <summary>
    /// Prepare a held or queued confirmation for the owner to persist in the same transaction as the signup.
    /// The submission is already locked and is the outbox primary key.
    /// </summary>
    public static SignupConfirmationMailIntentData? Prepare(
        SignupConfirmationMailOptions? options,
        IEmailTemplateAvailability templates,
        SignupSubmissionData submission,
        Participant participant,
        SignupEngine.Plan plan,
        SignupEngine.Context context,
        bool isEdit, bool queueDelivery = false
    )
    {
        if ((options?.RecordOutbox != true && !queueDelivery) || submission.ConfirmedAt is not { } recordedAt || participant.IsAnnulled)
            return null;

        // A reserve is not an accepted Junior place. Inconsistent tickets never send a confirmation.
        var template = TemplateFor(participant, plan, context);
        return template is null ? null : PrepareTemplate(templates, submission, participant, template,
            isEdit ? SignupConfirmationMailKind.UpdatedSignup : SignupConfirmationMailKind.NewSignup, recordedAt, queueDelivery);
    }

    internal static SignupConfirmationMailIntentData? PrepareOffer(IEmailTemplateAvailability templates,
        SignupSubmissionData submission, Participant participant, DateTime recordedAt) =>
        PrepareTemplate(templates, submission, participant, JuniorOfferTemplate, SignupConfirmationMailKind.JuniorOffer,
            recordedAt, queueDelivery: true);

    private static SignupConfirmationMailIntentData? PrepareTemplate(IEmailTemplateAvailability templates,
        SignupSubmissionData submission, Participant participant, string template, SignupConfirmationMailKind kind,
        DateTime recordedAt, bool queueDelivery)
    {
        var address = participant.Email.Trim();
        if (
            !MailAddress.TryCreate(address, out var validated)
            || !string.Equals(address, validated.Address, StringComparison.Ordinal)
        )
            return null;

        // As in the previous system sendEmailFromSignup: explicit English or a participant whose correspondence language is English.
        var language = LanguageFor(submission, participant);
        if (!templates.Supports(template, language))
            throw new InvalidOperationException("The signup confirmation template is missing.");

        return new SignupConfirmationMailIntentData
        {
            SignupSubmissionId = submission.Id,
            TemplateKey = template,
            Language = language,
            Kind = kind,
            RecordedAt = recordedAt,
            State = queueDelivery ? SignupConfirmationMailState.Queued : SignupConfirmationMailState.HeldForReview,
        };
    }

    internal static string LanguageFor(SignupSubmissionData submission, Participant participant) =>
        submission.Language == "en" || participant.PreferredLanguage != PreferredLanguage.Danish ? "en" : "da";
}
