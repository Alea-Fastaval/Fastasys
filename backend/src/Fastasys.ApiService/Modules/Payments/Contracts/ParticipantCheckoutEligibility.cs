using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;

namespace Fastasys.ApiService.Modules.Payments.Contracts;

// Junior acceptance is a ticket fact, not an age or a quoted balance. A reserve ticket always
// blocks checkout (even when other charges exist), as do inconsistent categories or duplicate accepted tickets.
public static class ParticipantCheckoutEligibility
{
    public static bool Allows(int categoryId, IEnumerable<TicketKind> ticketKinds)
    {
        var accepted = 0;
        foreach (var kind in ticketKinds)
        {
            if (kind == TicketKind.JuniorReserve) return false;
            if (kind == TicketKind.Junior) accepted++;
        }
        return categoryId == ParticipantCategoryIds.Junior ? accepted == 1 : accepted == 0;
    }
}
