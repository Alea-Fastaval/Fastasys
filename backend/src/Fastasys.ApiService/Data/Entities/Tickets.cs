using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace Fastasys.ApiService.Data.Entities;

/// <summary>
/// A ticket type (Infosys: indgang): an entrance, a night's sleep, an Alea membership, or anything else a participant
/// can buy, such as a fee, the party or a mattress. Infosys worked out what a type is from words in its name; here
/// Kind and IsAllConvention say it, and the name is only a label (agreed 2026-11-24). Infosys's "digital" in the name,
/// which only added "(Digital)" to the participant page, was dropped (the user, 2026-11-25).
/// </summary>
[Table("ticket_types")]
public class TicketType
{
    public const int MaxNameLength = 64;

    public int Id { get; set; }

    // Infosys: type, varchar(64)
    [MaxLength(MaxNameLength)]
    public string Name { get; set; } = string.Empty;

    // Infosys: pris, whole DKK
    public int Price { get; set; }

    // Infosys: start. Infosys stores a date and time, but only the day is ever used, so only the day is kept
    // (agreed 2026-11-24). It is one of the convention's days (agreed 2026-11-25).
    public DateOnly Day { get; set; }

    public TicketKind Kind { get; set; }

    public int? TicketCategoryId { get; set; }

    public TicketCategory? TicketCategory { get; set; }

    // "Partout": the ticket is for the whole convention, not only for Day. Infosys: "partout", "fastafamily", "alle"
    // or "leje" in the name (Indgang::spansAllConvention).
    public bool IsAllConvention { get; set; }

    // Who the signup gives the type to (agreed 2026-12-06; Infosys's signup looked for words in the name: "Barn",
    // "Ung", "Alea", "Arrangør", "FastaFamily"). Only entrance and sleep tickets use them; see TicketKinds.HasAudience.
    public TicketAgeGroup AgeGroup { get; set; } = TicketAgeGroup.All;

    public bool IsForAleaMembers { get; set; }

    public bool IsForOrganizers { get; set; }

    // Sleep tickets only: FastaFamily's sleeping area
    public bool IsFastaFamily { get; set; }

    // "Kan vælges i tilmeldingen": the signup only picks among these. Staff-only types (Infosys "GRATIST Overnatning",
    // "GRATIST Partout", the Ottofest tickets the signup doesn't sell) are left out, so they never compete with the
    // signup's own types (agreed 2026-12-06).
    public bool IsOfferedInSignup { get; set; } = true;
}

/// <summary>
/// What a ticket type is. Infosys worked it out from the name; the signup's kinds came with the signup (agreed
/// 2026-12-06): it picks a type by kind, and the kinds it sells once each (a mattress, the bus, a fee …) have their own.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<TicketKind>))]
public enum TicketKind
{
    // Infosys: "indgang" or "Dagsbillet" in the name (Indgang::isEntrance)
    Entrance,

    // Infosys: "overnatning" in the name (Indgang::isSleepTicket)
    Sleeping,

    // Infosys: "medlemskab" in the name (Indgang::isAleaMembership)
    AleaMembership,

    // Everything else: fees, the party, support, a mattress and the like
    Other,

    // Infosys "Indgang - Junior" and "Indgang - Junior Reserve" (the signup's junior:entrance), and "Indgang - Forælder"
    // (a parent's entrance). Entrances, as their names made them in Infosys.
    Junior,
    JuniorReserve,
    Parent,

    // Infosys "Leje af madras", "Billetgebyr", "Fastavalbussen", the party ticket (misc:party1, Infosys id 81),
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

/// <summary>How the kinds are grouped where Infosys grouped tickets by words in their names.</summary>
public static class TicketKinds
{
    // An entrance: Infosys's "indgang" or "Dagsbillet" in the name (Indgang::isEntrance), which included the junior and
    // parent entrances
    public static bool IsEntrance(TicketKind kind) =>
        kind is TicketKind.Entrance or TicketKind.Junior or TicketKind.JuniorReserve or TicketKind.Parent;

    // The kinds whose age group and Alea/organizer ticks the signup uses
    public static bool HasAudience(TicketKind kind) => kind is TicketKind.Entrance or TicketKind.Sleeping;
}

/// <summary>A ticket a participant has (Infosys: deltagere_indgang). A participant has a ticket type at most once.</summary>
[Table("participant_tickets")]
public class ParticipantTicket
{
    public int ParticipantId { get; set; }
    public virtual Participant Participant { get; set; } = null!;

    public int TicketTypeId { get; set; }
    public virtual TicketType TicketType { get; set; } = null!;
}
