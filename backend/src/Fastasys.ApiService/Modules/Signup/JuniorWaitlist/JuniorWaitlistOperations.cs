using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fastasys.ApiService.Contracts;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Communications.Contracts;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.ApiService.Modules.Payments.Hosted;
using Fastasys.ApiService.Modules.Signup.Confirmation;
using Fastasys.ApiService.Modules.Signup.Contracts;
using Fastasys.ApiService.Modules.Signup.Evaluation;
using Fastasys.ApiService.Modules.Signup.Forms;
using Fastasys.ApiService.Modules.Signup.Public;
using Fastasys.ApiService.Modules.Signup.Settings;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.ReadProjections.Payments;
using Fastasys.ApiService.ReadProjections.Signup;
using Fastasys.ApiService.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Modules.Signup.JuniorWaitlist;

public sealed record JuniorOfferRequest(int ExpectedSubmissionId, DateTime ExpectedUpdatedAt, int ExpectedReserveTicketId,
    int ExpectedAcceptedTicketId, decimal ExpectedTotal, int ExpectedPaid);
public sealed record JuniorWaitlistEntry(int ParticipantId, string Name, int? SubmissionId, DateTime UpdatedAt,
    int ReserveTicketId, decimal? OfferTotal, int Paid, string? UnavailableReason);
public sealed record JuniorWaitlistOverview(int Occupied, int Places, int Waiting, int ReservePlaces, int? AcceptedTicketId,
    string? UnavailableReason, IReadOnlyList<JuniorWaitlistEntry> Entries);
public sealed record JuniorPlaceOffer(int ParticipantId, int SubmissionId, decimal Total, int Paid);
public sealed record JuniorOfferResult(string? Reason, JuniorPlaceOffer? Offer = null);

// Owns the admission decision. No provider or SMTP call is made here: the accepted ticket, new confirmed
// revision, protected offer message and durable checkout are committed together under the signup quota lock.
public sealed class JuniorWaitlistOperations(FastasysDbContext db, SignupStatusReader statusReader,
    IPaymentPriceFacts prices, ITicketAssignmentWrites tickets, IParticipantCoreWrites participantWrites,
    ISignupSubmissionStore submissions, SignupConfirmationCapture capture, IEmailTemplateAvailability templates,
    ITemplateMailSender sender, IParticipantCheckoutQueue queue, IPublicPaymentLinkIssuer paymentLinks,
    IOptions<SignupConfirmationMailOptions> mailOptions, TimeProvider clock, ILogger<JuniorWaitlistOperations> logger)
{
    private sealed record Settings(SignupStatusDto Status, JuniorCapacity Capacity, int Places, int ReservePlaces,
        TicketType? Accepted, string? Reason);

    public async Task<JuniorWaitlistOverview> ListAsync(CancellationToken ct)
    {
        var settings = await ReadSettingsAsync(ct);
        var candidates = await db.Participants.AsNoTracking()
            .Where(p => p.CategoryId == ParticipantCategory.JuniorId && !p.IsAnnulled
                && p.Tickets.Count(t => t.TicketType.Kind == TicketKind.JuniorReserve) == 1
                && !p.Tickets.Any(t => t.TicketType.Kind == TicketKind.Junior))
            .OrderBy(p => p.Id).ToListAsync(ct);
        // Only the protected waitlist is returned, and no contact, guardian, address or credential appears in the DTO.
        var entries = new List<JuniorWaitlistEntry>(candidates.Count);
        foreach (var candidate in candidates)
        {
            var admission = await ReadAdmissionAsync(candidate.Id, ct);
            if (ParticipantCheckoutEligibility.Classify(candidate.CategoryId, admission.Select(t => t.Kind)) != ParticipantAdmissionStatus.JuniorReserve)
                continue;
            var reserve = admission.Single(t => t.Kind == TicketKind.JuniorReserve); // concurrent change; refresh instead of advertising a stale action
            var latest = await LatestAsync(candidate.Id, ct);
            decimal? total = settings.Accepted is { } accepted
                ? await NewTotalAsync(candidate, reserve, accepted, ct) : null;
            var reason = CandidateReason(candidate, latest, reserve, total);
            entries.Add(new(candidate.Id, Participant.DisplayName(candidate.FirstName, candidate.LastName, candidate.Nickname),
                latest?.Id, candidate.UpdatedAt, reserve.Id, total, candidate.AmountPaid, reason));
        }
        return new(settings.Capacity.Occupied, settings.Places, settings.Capacity.Reserve, settings.ReservePlaces,
            settings.Accepted?.Id, settings.Reason, entries);
    }

    public async Task<JuniorOfferResult> OfferAsync(int participantId, int actor, JuniorOfferRequest request, CancellationToken ct)
    {
        // The atomic cross-context path is deliberately unavailable in non-PostgreSQL databases.
        if (!db.Database.IsNpgsql()) return new("configurationUnavailable");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await JuniorCapacityFacts.LockAsync(db, ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM participants WHERE \"Id\" = {participantId} FOR UPDATE", ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM signup_config_modules WHERE \"Key\" = {SignupPublicContent.MainConfigKey} FOR SHARE", ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM ticket_types WHERE \"Kind\" IN ({nameof(TicketKind.Junior)}, {nameof(TicketKind.JuniorReserve)}) FOR SHARE", ct);
        var participant = await db.Participants.AsNoTracking().SingleOrDefaultAsync(p => p.Id == participantId, ct);
        if (participant is null) return new("notFound");
        var admission = await ReadAdmissionAsync(participantId, ct);
        if (ParticipantCheckoutEligibility.Classify(participant.CategoryId, admission.Select(t => t.Kind)) != ParticipantAdmissionStatus.JuniorReserve
            || participant.IsAnnulled || participant.CheckedInAt != null) return new("notWaiting");
        var latest = await LatestAsync(participant.Id, ct);
        if (latest?.Id != request.ExpectedSubmissionId || participant.UpdatedAt != request.ExpectedUpdatedAt)
            return new("changed");
        var reserve = admission.Single(t => t.Kind == TicketKind.JuniorReserve);
        if (reserve.Id != request.ExpectedReserveTicketId) return new("changed");
        var settings = await ReadSettingsAsync(ct);
        if (settings.Reason is { } unavailable) return new(unavailable);
        var accepted = settings.Accepted!;
        if (accepted.Id != request.ExpectedAcceptedTicketId) return new("changed");
        var total = await NewTotalAsync(participant, reserve, accepted, ct);
        if (total != request.ExpectedTotal || participant.AmountPaid != request.ExpectedPaid) return new("changed");
        if (CandidateReason(participant, latest, reserve, total) is { } reason) return new(reason);
        var now = clock.GetUtcNow().UtcDateTime;
        if (latest!.ConfirmedAt > now) return new("changed");
        var language = SignupConfirmationMail.LanguageFor(latest, participant);
        var options = mailOptions.Value;
        if (!templates.Supports(SignupConfirmationMail.JuniorOfferTemplate, language)) return new("templateUnavailable");
        var content = new SignupConfirmationContent(language);
        var placeholderValues = content.TemplateValues(SignupConfirmationMail.JuniorOfferTemplate,
            settings.Status.ConventionStart?.Year ?? now.Year, participant.Id.ToString(CultureInfo.InvariantCulture), participant.FirstName,
            "", content.PaymentDetails(total, participant.AmountPaid), options.RegistrationUrl!, null, options.ContactEmail!);
        if (!await sender.CanRenderAsync(SignupConfirmationMail.JuniorOfferTemplate, language, placeholderValues, ct))
            return new("templateUnavailable");

        // Replace the single reserve entitlement only; the participant's activity wishes, food, wear,
        // original registration timestamp and all other selections remain unchanged.
        var transaction = tx.GetDbTransaction();
        await tickets.ReplaceReviewedAsync(participant.Id, [reserve.Id], [accepted.Id], transaction, ct);
        await participantWrites.ConfirmSignupAsync(participant.Id,
            new Dictionary<string, object?> { [nameof(Participant.UpdatedAt)] = now }, participant.AmountPaid,
            participant.CheckedInAt, transaction, ct);
        // Participant load/review uses persisted facts, not the raw signup JSON. Reference the previous
        // confirmed submission and retain only its validated signup email needed for receipt authorization.
        // Do not duplicate guardian, health, contact or free-text form data.
        var revision = new SignupSubmissionData
        {
            Token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(SignupSubmissionData.TokenLength / 2)),
            Data = JsonSerializer.Serialize(new { practical = new { email = SignupRecipientFacts.AuthorizedRecipient(participant, latest) }, juniorOffer = new { previousSubmissionId = latest.Id } }),
            Language = latest.Language,
            ParticipantId = participant.Id,
            CreatedAt = now,
            ReviewedTotal = total,
            ReviewedPaid = participant.AmountPaid,
        };
        revision.Id = await submissions.CreateAsync(revision, ct, transaction);
        revision.ConfirmedAt = now;
        var intent = SignupConfirmationMail.PrepareOffer(templates, revision, participant, now)!;
        intent = await capture.ProtectAsync(intent, participant, settings.Status,
            new SignupSubmitResultDto(new JsonObject(), new JsonObject(), total, participant.AmountPaid), ct);
        // Unlike a regular participant's signup, this staff choice can be retried later without losing their reservation.
        if (intent.State != SignupConfirmationMailState.Queued) return new("deliveryUnavailable");
        await submissions.ConfirmAsync(revision, intent, transaction, ct);
        if (total > participant.AmountPaid) await queue.EnqueueAsync(participant.Id, revision.Id, transaction, ct);
        db.AuditEntries.Add(new AuditEntry
        {
            OccurredAtUtc = now,
            ActorUserId = actor,
            TargetType = "participant",
            TargetId = participant.Id.ToString(CultureInfo.InvariantCulture),
            Action = "juniorOffer",
            ChangedFields = ["juniorAdmission"],
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        logger.LogInformation("Junior place offered to participant {ParticipantId} by staff {UserId} in signup revision {SubmissionId}",
            participantId, actor, revision.Id);
        return new(null, new(participantId, revision.Id, total, participant.AmountPaid));
    }

    private async Task<Settings> ReadSettingsAsync(CancellationToken ct)
    {
        var status = await statusReader.ReadAsync(ct);
        var definition = await db.SignupConfigModules.AsNoTracking().Where(m => m.Key == SignupPublicContent.MainConfigKey)
            .Select(m => m.Definition).SingleOrDefaultAsync(ct);
        var config = definition is null ? new JsonObject() : SignupFormJson.ParseConfig(definition);
        var places = SignupPublicContent.NumberOf(config["max_junior_tickets"]);
        var reservePlaces = SignupPublicContent.NumberOf(config["max_junior_reserve"]);
        var capacity = await JuniorCapacityFacts.ReadAsync(db, ct);
        var types = await db.TicketTypes.AsNoTracking().Where(t => t.Kind == TicketKind.Junior && t.IsOfferedInSignup).Take(2).ToListAsync(ct);
        var accepted = types.Count == 1 && types[0].Price >= 0 ? types[0] : null;
        var reason = !status.IsJuniorSignupOpen ? "signupClosed"
            : places <= 0 || accepted is null ? "configurationUnavailable"
            : capacity.Occupied >= places ? "full"
            : !capture.Enabled || !sender.IsConfigured ? "deliveryUnavailable" : null;
        return new(status, capacity, places, reservePlaces, accepted, reason);
    }

    private Task<List<TicketType>> ReadAdmissionAsync(int participantId, CancellationToken ct) => db.ParticipantTickets.AsNoTracking()
        .Where(t => t.ParticipantId == participantId && (t.TicketType.Kind == TicketKind.Junior || t.TicketType.Kind == TicketKind.JuniorReserve))
        .Select(t => t.TicketType).ToListAsync(ct);

    private Task<SignupSubmission?> LatestAsync(int participantId, CancellationToken ct) => db.SignupSubmissions.AsNoTracking()
        .Where(s => s.ParticipantId == participantId && s.ConfirmedAt != null)
        .OrderByDescending(s => s.ConfirmedAt).ThenByDescending(s => s.Id).FirstOrDefaultAsync(ct);

    private async Task<decimal> NewTotalAsync(Participant participant, TicketType reserve, TicketType accepted, CancellationToken ct) =>
        (await prices.ReadAsync(participant.Id, participant.OriginalPrice ?? 0, participant.FinancialSupport, participant.OrganizerAreaId,
            participant.GameActivityId, ct)).SignupTotal - reserve.Price + accepted.Price;

    private string? CandidateReason(Participant participant, SignupSubmission? latest, TicketType reserve, decimal? total)
    {
        if (participant.CheckedInAt != null || latest is null || reserve.Price != 0 || total is null or < 0
            || SignupRecipientFacts.AuthorizedRecipient(participant, latest) is null
            || string.IsNullOrEmpty(participant.PasswordHash) || ParticipantPasswords.IsLocked(participant, clock.GetUtcNow().UtcDateTime)) return "notEligible";
        if (total > participant.AmountPaid)
        {
            var balance = total.Value - participant.AmountPaid;
            if (balance != decimal.Truncate(balance) || balance > 10_000_000
                || new PaymentContact(participant.FirstName, participant.LastName, participant.Email, participant.PhoneNumber).Validated() is null)
                return "notEligible";
            if (!queue.Enabled || !paymentLinks.IsHostedEnabled) return "deliveryUnavailable";
        }
        return null;
    }
}
