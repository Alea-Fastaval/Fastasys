using System.ComponentModel.DataAnnotations.Schema;
using System.ComponentModel.DataAnnotations;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Modules.Tickets.Domain;

namespace Fastasys.ApiService.Data.Entities;

/// <summary>
/// A ticket type (the previous system: indgang): an entrance, a night's sleep, an Alea membership, or anything else a participant
/// can buy, such as a fee, the party or a mattress. The previous system worked out what a type is from words in its name; here
/// Kind and IsAllConvention say it, and the name is only a label (agreed 2026-11-24). The previous system's "digital" in the name,
/// which only added "(Digital)" to the participant page, was dropped (the user, 2026-11-25).
/// </summary>
[Table("ticket_types")]
public class TicketType
{
    public const int MaxNameLength = TicketTypeRules.MaxNameLength;

    public int Id { get; set; }

    // The previous system: type, varchar(64)
    [MaxLength(MaxNameLength)]
    public string Name { get; set; } = string.Empty;

    // The previous system: pris, whole DKK
    public int Price { get; set; }

    // The previous system: start. The previous system stores a date and time, but only the day is ever used, so only the day is kept
    // (agreed 2026-11-24). It is one of the convention's days (agreed 2026-11-25).
    public DateOnly Day { get; set; }

    public TicketKind Kind { get; set; }

    public int? TicketCategoryId { get; set; }

    public TicketCategory? TicketCategory { get; set; }

    // "Partout": the ticket is for the whole convention, not only for Day. The previous system: "partout", "fastafamily", "alle"
    // or "leje" in the name (Indgang::spansAllConvention).
    public bool IsAllConvention { get; set; }

    // Who the signup gives the type to (agreed 2026-12-06; the previous system's signup looked for words in the name: "Barn",
    // "Ung", "Alea", "Arrangør", "FastaFamily"). Only entrance and sleep tickets use them; see TicketKinds.HasAudience.
    public TicketAgeGroup AgeGroup { get; set; } = TicketAgeGroup.All;

    public bool IsForAleaMembers { get; set; }

    public bool IsForOrganizers { get; set; }

    // Sleep tickets only: FastaFamily's sleeping area
    public bool IsFastaFamily { get; set; }

    // "Kan vælges i tilmeldingen": the signup only picks among these. Staff-only types (the previous system "GRATIST Overnatning",
    // "GRATIST Partout", the Ottofest tickets the signup doesn't sell) are left out, so they never compete with the
    // signup's own types (agreed 2026-12-06).
    public bool IsOfferedInSignup { get; set; } = true;
}

/// <summary>A ticket a participant has (the previous system: deltagere_indgang). A participant has a ticket type at most once.</summary>
[Table("participant_tickets")]
public class ParticipantTicket
{
    public int ParticipantId { get; set; }
    public virtual Participant Participant { get; set; } = null!;

    public int TicketTypeId { get; set; }
    public virtual TicketType TicketType { get; set; } = null!;
}
