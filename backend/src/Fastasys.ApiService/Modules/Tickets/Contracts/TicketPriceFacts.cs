namespace Fastasys.ApiService.Modules.Tickets.Contracts;

public record TicketPriceFact(TicketKind Kind, int Price, string Name = "");

public static class TicketPriceRules
{
    public static decimal Entry(IEnumerable<TicketPriceFact> tickets) =>
        tickets.Where(t => TicketKinds.IsEntrance(t.Kind) || t.Kind == TicketKind.Sleeping).Sum(t => (decimal)t.Price);
    public static decimal Alea(IEnumerable<TicketPriceFact> tickets) =>
        tickets.Where(t => t.Kind == TicketKind.AleaMembership).Sum(t => (decimal)t.Price);
    public static decimal Other(IEnumerable<TicketPriceFact> tickets) =>
        tickets.Where(t => !TicketKinds.IsEntrance(t.Kind) && t.Kind is not (TicketKind.Sleeping or TicketKind.AleaMembership)).Sum(t => (decimal)t.Price);
}
