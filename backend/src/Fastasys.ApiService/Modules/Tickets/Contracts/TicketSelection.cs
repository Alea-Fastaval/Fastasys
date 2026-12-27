namespace Fastasys.ApiService.Modules.Tickets.Contracts;

public static class TicketSelection
{
    public static TicketAgeGroup? AgeGroup(int? age, int childBelow, int youngBelow) => age is int years
        ? years < childBelow ? TicketAgeGroup.Child : years < youngBelow ? TicketAgeGroup.Young : TicketAgeGroup.Adult
        : null;

    public static IReadOnlyList<TicketOption> Matching(IEnumerable<TicketOption> offered, Func<TicketOption, bool> fits, TicketAgeGroup? ageGroup)
    {
        var candidates = offered.Where(fits).ToList();
        if (ageGroup is not { } group) return candidates;
        var own = candidates.Where(type => type.AgeGroup == group).ToList();
        return own.Count > 0 ? own : candidates.Where(type => type.AgeGroup == TicketAgeGroup.All).ToList();
    }

    public static bool FitsEntrance(TicketOption type, bool partout, DateOnly? day, bool alea, bool organizer) =>
        type.Kind == TicketKind.Entrance && type.IsAllConvention == partout && !type.IsFastaFamily
        && (partout ? type.IsForAleaMembers == alea && type.IsForOrganizers == organizer
                   : day != null && type.Day == day && !type.IsForAleaMembers && !type.IsForOrganizers);

    public static bool FitsSleeping(TicketOption type, bool partout, DateOnly? day, bool family, bool organizer) =>
        type.Kind == TicketKind.Sleeping && type.IsAllConvention == partout && !type.IsForAleaMembers
        && (partout ? type.IsFastaFamily == family && type.IsForOrganizers == organizer
                   : day != null && type.Day == day && !type.IsFastaFamily && !type.IsForOrganizers);
}
