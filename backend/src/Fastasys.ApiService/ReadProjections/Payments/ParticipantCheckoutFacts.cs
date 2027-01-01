using System.Data;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.ApiService.Modules.Payments.Hosted;
using Fastasys.ApiService.Modules.Payments.Public;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.ReadProjections.Payments;

public sealed record ParticipantCheckoutView(Participant Participant, SignupSubmission Submission, PublicPaymentSummary Summary)
{
    public decimal Amount => Math.Max(0, Summary.Total - Summary.Paid);
}

// One canonical pricing/eligibility snapshot shared by the link endpoints and the checkout worker.
public sealed class ParticipantCheckoutFacts(FastasysDbContext db, IPaymentPriceFacts prices, IParticipantTicketFacts tickets, TimeProvider clock)
{
    public static bool HasValidContact(Participant participant) =>
        new PaymentContact(participant.FirstName, participant.LastName, participant.Email, participant.PhoneNumber).Validated() is not null;

    public async Task<ParticipantCheckoutView?> ReadAsync(int participantId, int submissionId, CancellationToken ct)
    {
        await using var tx = db.Database.IsRelational() && db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct) : null;
        var participant = await db.Participants.AsNoTracking().SingleOrDefaultAsync(p => p.Id == participantId, ct);
        var submission = await db.SignupSubmissions.AsNoTracking()
            .Where(s => s.ParticipantId == participantId && s.ConfirmedAt != null)
            .OrderByDescending(s => s.ConfirmedAt).ThenByDescending(s => s.Id).FirstOrDefaultAsync(ct);
        if (participant is null || submission is null || submission.Id != submissionId
            || participant.IsAnnulled || participant.CheckedInAt != null
            || ParticipantPasswords.IsLocked(participant, clock.GetUtcNow().UtcDateTime)) return null;

        var ticketRows = await tickets.ReadPricesAsync(participant.Id, ct);
        if (!ParticipantCheckoutEligibility.Allows(participant.CategoryId, ticketRows.Select(t => t.Kind))) return null;
        var total = (await prices.ReadAsync(participant.Id, participant.OriginalPrice ?? 0, participant.FinancialSupport,
            participant.OrganizerAreaId, participant.GameActivityId, ct)).SignupTotal;
        var lines = ticketRows.OrderBy(ticket => ticket.Kind).ThenBy(ticket => ticket.Name)
            .Select(ticket => new PublicPaymentLine(ticket.Name, ticket.Price)).ToList();
        var other = total - lines.Sum(line => line.Amount);
        if (other != 0) lines.Add(new PublicPaymentLine(null, other));
        if (tx != null) await tx.CommitAsync(ct);
        return new(participant, submission, new(lines, total, participant.AmountPaid));
    }
}
