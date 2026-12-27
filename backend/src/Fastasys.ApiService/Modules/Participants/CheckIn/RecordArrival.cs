using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Participants.Domain;
using Fastasys.ApiService.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Modules.Participants.CheckIn;

public record ArrivalFailure(string Reason, string Message, int? ParticipantId = null);
public record ArrivalResult<T>(T? Value, ArrivalFailure? Failure) where T : class;

public sealed class RecordArrival(
    FastasysDbContext db,
    IOptions<ConventionOptions> convention,
    TimeProvider clock,
    IArrivalFacts facts,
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
        var changed = previousCheckIn is not null;
        if (participant.CheckInBalance is int balance && balance != 0)
        {
            changed = true;
            participant.AmountPaid -= balance;
            participant.CheckInBalance = null;
        }
        participant.CheckedInAt = null;
        participant.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        {
            if (await CurrentCheckInAsync(participant.Id, ct) != previousCheckIn)
                return new(null, new("checkInChanged", "The participant check-in status changed. Reload and retry.", participant.Id));
            return new(null, PaymentChanged(participant.Id));
        }
        if (changed) await changes.PublishAsync();
        return new(new(participant.Id, participant.DisplayName()), null);
    }

    private async Task<ArrivalResult<CheckInResultDto>> CheckInAsync(Participant participant, bool addPaymentNote, CancellationToken ct)
    {
        if (participant.CheckedInAt != null) return new(null, new("alreadyCheckedIn", "The participant is already checked in", participant.Id));
        if (participant.IsAnnulled) return new(null, new("annulled", "The participant is annulled", participant.Id));

        var now = clock.GetUtcNow().UtcDateTime;
        participant.CheckedInAt = now;
        participant.UpdatedAt = now;
        var checkInTotal = await facts.CheckInTotalAsync(participant.Id, ct);
        var (total, balance) = ArrivalSettlement.Settle(participant.AmountPaid, checkInTotal);
        participant.CheckInBalance = balance;
        participant.AmountPaid = total;
        if (addPaymentNote && balance != 0)
            participant.PaymentNote += "\n" + ArrivalSettlement.PaymentNoteLine(balance, ParticipantRules.DanishDate(now));

        var sleepsOnPremises = await facts.SleepsOnPremisesAsync(participant.Id, ct);
        var dates = await ConventionOptions.ReadEffectiveAsync(db, convention.Value, ct);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        {
            if (await CurrentCheckInAsync(participant.Id, ct) is not null)
                return new(null, new("alreadyCheckedIn", "The participant is already checked in", participant.Id));
            return new(null, PaymentChanged(participant.Id));
        }
        await changes.PublishAsync();
        return new(new(participant.Id, participant.DisplayName(), balance, sleepsOnPremises,
            ParticipantRules.IsUnder18(participant.BirthDate, dates.Start)), null);
    }

    private async Task<(Participant?, ArrivalFailure?)> FindParticipantAsync(string? input, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(input) || input == "0") return (null, new("noInput", "The participant id is missing"));
        var year = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(clock.GetUtcNow(), "Europe/Copenhagen").Year;
        var id = ParticipantBadge.ParticipantIdOf(input, year);
        var participant = id == null ? null : await db.Participants.SingleOrDefaultAsync(p => p.Id == id, ct);
        return participant == null ? (null, NotFound()) : (participant, null);
    }

    private Task<DateTime?> CurrentCheckInAsync(int id, CancellationToken ct) =>
        db.Participants.AsNoTracking().Where(p => p.Id == id).Select(p => p.CheckedInAt).SingleOrDefaultAsync(ct);

    private static ArrivalFailure NotFound() => new("notFound", "No participant has that id");
    private static ArrivalFailure PaymentChanged(int id) => new("paymentChanged", "The participant balance changed. Reload and retry.", id);
}
