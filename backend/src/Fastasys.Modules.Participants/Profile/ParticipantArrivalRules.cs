using Fastasys.ApiService.Contracts;
using Fastasys.ApiService.Modules.Participants.Contracts;

namespace Fastasys.Modules.Participants.Profile;

internal static class ParticipantArrivalRules
{
    internal static ParticipantArrivalWriteOutcome Refusal(ParticipantProfileData? row, ParticipantArrivalMutation mutation)
    {
        if (row is null) return ParticipantArrivalWriteOutcome.NotFound;
        if (row.CheckedInAt != mutation.ExpectedCheckedInAt)
            return mutation.CheckedInAt is not null && row.CheckedInAt is not null
                ? ParticipantArrivalWriteOutcome.AlreadyCheckedIn : ParticipantArrivalWriteOutcome.CheckInChanged;
        if (mutation.CheckedInAt is not null && row.IsAnnulled) return ParticipantArrivalWriteOutcome.Annulled;
        if (row.AmountPaid != mutation.ExpectedAmountPaid) return ParticipantArrivalWriteOutcome.PaymentChanged;
        return ParticipantArrivalWriteOutcome.Saved;
    }

    internal static void Apply(ParticipantProfileData row, ParticipantArrivalMutation mutation)
    {
        row.AmountPaid = mutation.AmountPaid;
        row.CheckInBalance = mutation.CheckInBalance;
        row.CheckedInAt = mutation.CheckedInAt;
        row.UpdatedAt = mutation.UpdatedAt;
        if (mutation.AppendPaymentNote is not null) row.PaymentNote += mutation.AppendPaymentNote;
    }
}
