namespace Fastasys.ApiService.Modules.Tickets.Contracts;

// A ticket type the signup may pick (IsOfferedInSignup), or one a participant who edits their signup has. The name
// is only needed for a staff-given ticket's line in the breakdown.
public sealed record TicketOption(
    int Id,
    int Price,
    DateOnly Day,
    TicketKind Kind,
    bool IsAllConvention,
    TicketAgeGroup AgeGroup = TicketAgeGroup.All,
    bool IsForAleaMembers = false,
    bool IsForOrganizers = false,
    bool IsFastaFamily = false,
    bool IsOfferedInSignup = true,
    string Name = ""
);
