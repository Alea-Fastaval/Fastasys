using Fastasys.ApiService.Contracts;
using Fastasys.ApiService.Modules.Communications.Contracts;
using Fastasys.ApiService.Modules.Signup.Evaluation;
using System.Net.Mail;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Tickets.Contracts;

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

    /// <summary>
    /// Prepare a held standard confirmation for the owner to persist in the same transaction as the signup.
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

        // The previous system setupSignupEmail makes its Junior/reserve distinction by the tickets, not age alone.
        // Do not quietly replace those messages by a standard adult confirmation.
        var preparedTicketIds = plan.TicketTypeIds.Concat(plan.KeptTicketTypeIds).ToHashSet();
        if (
            participant.CategoryId == ParticipantCategory.JuniorId
            || context
                .Tickets.Concat(context.OwnTickets)
                .Any(ticket =>
                    preparedTicketIds.Contains(ticket.Id)
                    && ticket.Kind is TicketKind.Junior or TicketKind.JuniorReserve
                )
        )
            return null;

        var address = participant.Email.Trim();
        if (
            !MailAddress.TryCreate(address, out var validated)
            || !string.Equals(address, validated.Address, StringComparison.Ordinal)
        )
            return null;

        // As in the previous system sendEmailFromSignup: explicit English or a participant whose correspondence language is English.
        var language =
            submission.Language == "en" || participant.PreferredLanguage != PreferredLanguage.Danish ? "en" : "da";
        if (!templates.Supports(StandardTemplate, language))
            throw new InvalidOperationException("The standard signup confirmation template is missing.");

        return new SignupConfirmationMailIntentData
        {
            SignupSubmissionId = submission.Id,
            TemplateKey = StandardTemplate,
            Language = language,
            Kind = isEdit ? SignupConfirmationMailKind.UpdatedSignup : SignupConfirmationMailKind.NewSignup,
            RecordedAt = recordedAt,
            State = queueDelivery ? SignupConfirmationMailState.Queued : SignupConfirmationMailState.HeldForReview,
        };
    }
}
