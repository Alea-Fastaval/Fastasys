using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;

namespace Fastasys.ApiService.ReadProjections.Payments;

public enum ParticipantAdmissionStatus { Standard, JuniorAccepted, JuniorReserve, Invalid }

// Junior acceptance is a ticket fact, not an age or a quoted balance. A reserve ticket always
// blocks checkout (even when other charges exist), as do inconsistent categories or duplicate accepted tickets.
public static class ParticipantCheckoutEligibility
{
    public static bool Allows(int categoryId, IEnumerable<TicketKind> ticketKinds) =>
        Classify(categoryId, ticketKinds) is ParticipantAdmissionStatus.Standard or ParticipantAdmissionStatus.JuniorAccepted;

    public static ParticipantAdmissionStatus Classify(int categoryId, IEnumerable<TicketKind> ticketKinds)
    {
        var accepted = 0;
        var reserve = 0;
        foreach (var kind in ticketKinds)
        {
            if (kind == TicketKind.JuniorReserve) reserve++;
            if (kind == TicketKind.Junior) accepted++;
        }
        if (categoryId != ParticipantCategoryIds.Junior)
            return accepted == 0 && reserve == 0 ? ParticipantAdmissionStatus.Standard : ParticipantAdmissionStatus.Invalid;
        return (accepted, reserve) switch
        {
            (1, 0) => ParticipantAdmissionStatus.JuniorAccepted,
            (0, 1) => ParticipantAdmissionStatus.JuniorReserve,
            _ => ParticipantAdmissionStatus.Invalid,
        };
    }
}
