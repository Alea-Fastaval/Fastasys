using System.Text.Json.Serialization;

namespace Fastasys.ApiService.Modules.Tickets.Contracts;

/// <summary>
/// What a ticket type is. The previous system worked it out from the name; the signup's kinds came with the signup (agreed
/// 2026-12-06): it picks a type by kind, and the kinds it sells once each (a mattress, the bus, a fee …) have their own.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<TicketKind>))]
public enum TicketKind
{
    // The previous system: "indgang" or "Dagsbillet" in the name (Indgang::isEntrance)
    Entrance,

    // The previous system: "overnatning" in the name (Indgang::isSleepTicket)
    Sleeping,

    // The previous system: "medlemskab" in the name (Indgang::isAleaMembership)
    AleaMembership,

    // Everything else: fees, the party, support, a mattress and the like
    Other,

    // The previous system "Indgang - Junior" and "Indgang - Junior Reserve" (the signup's junior:entrance), and "Indgang - Forælder"
    // (a parent's entrance). Entrances, as their names made them in the previous system.
    Junior,
    JuniorReserve,
    Parent,

    // The previous system "Leje af madras", "Billetgebyr", "Fastavalbussen", the party ticket (misc:party1, the previous system id 81),
    // "Rig onkel - N" and "Hemmelig onkel - N" (price N) and "Bankoverførselsgebyr" (id 37)
    Mattress,
    TicketFee,
    Bus,
    Party,
    RichUncle,
    SecretUncle,
    BankFee,
}

/// <summary>
/// The age a ticket type is for, from the participant's age at the convention's start: Child below age_kid (15),
/// Young below age_young (21), else Adult. The signup prefers a type for the participant's own group over one for All.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<TicketAgeGroup>))]
public enum TicketAgeGroup
{
    All,
    Child,
    Young,
    Adult,
}

/// <summary>How the kinds are grouped where the previous system grouped tickets by words in their names.</summary>
public static class TicketKinds
{
    public static bool IsJuniorAdmission(TicketKind? kind) => kind is TicketKind.Junior or TicketKind.JuniorReserve;

    // An entrance: the previous system's "indgang" or "Dagsbillet" in the name (Indgang::isEntrance), which included the junior and
    // parent entrances
    public static bool IsEntrance(TicketKind kind) =>
        kind is TicketKind.Entrance or TicketKind.Junior or TicketKind.JuniorReserve or TicketKind.Parent;

    // The kinds whose age group and Alea/organizer ticks the signup uses
    public static bool HasAudience(TicketKind kind) => kind is TicketKind.Entrance or TicketKind.Sleeping;
}
