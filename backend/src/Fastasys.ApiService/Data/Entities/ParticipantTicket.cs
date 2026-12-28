using System.ComponentModel.DataAnnotations.Schema;

namespace Fastasys.ApiService.Data.Entities;

/// <summary>A ticket a participant has (the previous system: deltagere_indgang). A participant has a ticket type at most once.</summary>
[Table("participant_tickets")]
public class ParticipantTicket
{
    public int ParticipantId { get; set; }
    public virtual Participant Participant { get; set; } = null!;

    public int TicketTypeId { get; set; }
    public virtual TicketType TicketType { get; set; } = null!;
}
