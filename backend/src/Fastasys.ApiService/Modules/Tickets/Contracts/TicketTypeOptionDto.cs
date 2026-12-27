namespace Fastasys.ApiService.Modules.Tickets.Contracts;

// A ticket type in the edit page's select and list, and in the participant search's Indgang section. The pages show
// it as "{Name} ({short day of Day})" and the search as "{Name} {short day of Day}". A type without a day of its own
// (TicketTypesController.HasOwnDay) shows "Partout" instead of the day, or only the name for an Alea membership.
public record TicketTypeOptionDto(int Id, string Name, DateOnly Day, TicketKind Kind, bool IsAllConvention);
