using Fastasys.ApiService.Services;
using Fastasys.ApiService.Modules.Signup.Evaluation;
using System.Net.Mail;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Tickets.Contracts;

namespace Fastasys.ApiService.Modules.Signup.Confirmation;

public sealed class SignupConfirmationMailOptions
{
    public const string Section = "SignupConfirmationMail";

    // Recording is opt-in. This is not a switch for sending email.
    public bool RecordOutbox { get; set; }
}

public static class SignupConfirmationMail
{
    public const string StandardTemplate = "signup-confirmation";

    /// <summary>
    /// Stage a held standard confirmation in the same save/transaction as the signup itself. The caller must not
    /// save separately. The submission is already locked by the confirm endpoint and is the outbox primary key.
    /// </summary>
    public static void Stage(
        FastasysDbContext db,
        SignupConfirmationMailOptions? options,
        SignupSubmission submission,
        Participant participant,
        SignupEngine.Plan plan,
        SignupEngine.Context context,
        bool isEdit
    )
    {
        if (options?.RecordOutbox != true || submission.ConfirmedAt is not { } recordedAt || participant.IsAnnulled)
            return;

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
            return;

        var address = participant.Email.Trim();
        if (
            !MailAddress.TryCreate(address, out var validated)
            || !string.Equals(address, validated.Address, StringComparison.Ordinal)
        )
            return;

        // As in the previous system sendEmailFromSignup: explicit English or a participant whose correspondence language is English.
        var language =
            submission.Language == "en" || participant.PreferredLanguage != PreferredLanguage.Danish ? "en" : "da";
        if (
            !EmailTemplateCatalog.All.TryGetValue(StandardTemplate, out var template)
            || !template.Versions.ContainsKey(language)
        )
            throw new InvalidOperationException("The standard signup confirmation template is missing.");

        db.SignupConfirmationMailIntents.Add(
            new SignupConfirmationMailIntent
            {
                SignupSubmissionId = submission.Id,
                TemplateKey = template.Key,
                Language = language,
                Kind = isEdit ? SignupConfirmationMailKind.UpdatedSignup : SignupConfirmationMailKind.NewSignup,
                RecordedAt = recordedAt,
            }
        );
    }
}
