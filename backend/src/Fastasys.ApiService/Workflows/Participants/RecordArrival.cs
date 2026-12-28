using Fastasys.ApiService.Modules.Participants.CheckIn;
using Fastasys.ApiService.Conventions;
using Fastasys.ApiService.Modules.Payments.Domain;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Workflows.Participants;

public record ArrivalFailure(string Reason, string Message, int? ParticipantId = null);
public record ArrivalResult<T>(T? Value, ArrivalFailure? Failure) where T : class;

public sealed class RecordArrival(
    FastasysDbContext db,
    IOptions<ConventionOptions> convention,
    TimeProvider clock,
    IArrivalFacts facts,
    IParticipantCoreWrites writes,
    ICheckInChangePublisher changes
)
{
    public async Task<ArrivalResult<CheckInResultDto>> CheckInAsync(string? input, bool addPaymentNote, CancellationToken ct)
    {
        var (participant, failure) = await FindParticipantAsync(input, ct);
        if (failure != null) return new(null, failure);
        return await CheckInAsync(participant!, addPaymentNote, ct);
    }

    public async Task<ArrivalResult<CheckInResultDto>> CheckInByIdAsync(int id, bool addPaymentNote, CancellationToken ct)
    {
        var participant = await db.Participants.SingleOrDefaultAsync(p => p.Id == id, ct);
        if (participant == null) return new(null, NotFound());
        return await CheckInAsync(participant, addPaymentNote, ct);
    }

    public async Task<ArrivalResult<CheckInUndoResultDto>> UndoAsync(string? input, CancellationToken ct)
    {
        var (participant, failure) = await FindParticipantAsync(input, ct);
        if (participant == null) return new(null, failure);

        // The existing undo restores exactly the settled difference. A zero balance remains zero.
        var previousCheckIn = participant.CheckedInAt;
        var settled = participant.CheckInBalance is int balance && balance != 0;
        var changed = previousCheckIn is not null || settled;
        var mutation = new ParticipantArrivalMutation(participant.Id, participant.AmountPaid, previousCheckIn,
            settled ? participant.AmountPaid - participant.CheckInBalance!.Value : participant.AmountPaid,
            settled ? null : participant.CheckInBalance, null, clock.GetUtcNow().UtcDateTime, null);
        var saved = await writes.ApplyArrivalAsync(mutation, ct);
        if (saved != ParticipantArrivalWriteOutcome.Saved) return new(null, Failure(saved, participant.Id));
        await db.Entry(participant).ReloadAsync(ct);
        if (changed) await changes.PublishAsync();
        return new(new(participant.Id, participant.DisplayName()), null);
    }

    private async Task<ArrivalResult<CheckInResultDto>> CheckInAsync(Participant participant, bool addPaymentNote, CancellationToken ct)
    {
        if (participant.CheckedInAt != null) return new(null, new("alreadyCheckedIn", "The participant is already checked in", participant.Id));
        if (participant.IsAnnulled) return new(null, new("annulled", "The participant is annulled", participant.Id));

        var now = clock.GetUtcNow().UtcDateTime;
        var checkInTotal = await facts.CheckInTotalAsync(participant.Id, ct);
        var (total, balance) = ArrivalSettlement.Settle(participant.AmountPaid, checkInTotal);

        var sleepsOnPremises = await facts.SleepsOnPremisesAsync(participant.Id, ct);
        var dates = await ConventionOptions.ReadEffectiveAsync(db, convention.Value, ct);
        var note = addPaymentNote && balance != 0 ? "\n" + ArrivalSettlement.PaymentNoteLine(balance, ConventionTime.DateFromStoredUtc(now)) : null;
        var saved = await writes.ApplyArrivalAsync(new(participant.Id, participant.AmountPaid, participant.CheckedInAt,
            total, balance, now, now, note), ct);
        if (saved != ParticipantArrivalWriteOutcome.Saved) return new(null, Failure(saved, participant.Id));
        await db.Entry(participant).ReloadAsync(ct);
        await changes.PublishAsync();
        return new(new(participant.Id, participant.DisplayName(), balance, sleepsOnPremises,
            ParticipantRules.IsUnder18(participant.BirthDate, dates.Start)), null);
    }

    private async Task<(Participant?, ArrivalFailure?)> FindParticipantAsync(string? input, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(input) || input == "0") return (null, new("noInput", "The participant id is missing"));
        var year = ConventionTime.DateAt(clock.GetUtcNow()).Year;
        var id = ParticipantBadge.ParticipantIdOf(input, year);
        var participant = id == null ? null : await db.Participants.SingleOrDefaultAsync(p => p.Id == id, ct);
        return participant == null ? (null, NotFound()) : (participant, null);
    }

    private static ArrivalFailure Failure(ParticipantArrivalWriteOutcome outcome, int id) => outcome switch
    {
        ParticipantArrivalWriteOutcome.NotFound => NotFound(),
        ParticipantArrivalWriteOutcome.AlreadyCheckedIn => new("alreadyCheckedIn", "The participant is already checked in", id),
        ParticipantArrivalWriteOutcome.CheckInChanged => new("checkInChanged", "The participant check-in status changed. Reload and retry.", id),
        ParticipantArrivalWriteOutcome.Annulled => new("annulled", "The participant is annulled", id),
        _ => PaymentChanged(id),
    };

    private static ArrivalFailure NotFound() => new("notFound", "No participant has that id");
    private static ArrivalFailure PaymentChanged(int id) => new("paymentChanged", "The participant balance changed. Reload and retry.", id);
}
