using Fastasys.ApiService.Contracts;
using Fastasys.ApiService.Modules.Participants.Contracts;
using System.ComponentModel.DataAnnotations.Schema;

namespace Fastasys.ApiService.Data.Entities;

// Transitional read projection; Participants owns the scalar profile model.
[Table("participants")]
public class Participant : ParticipantProfileData
{
    public virtual Country Country { get; set; } = null!;

    public virtual ParticipantCategory Category { get; set; } = null!;

    public virtual OrganizerArea? OrganizerArea { get; set; }

    public virtual Participant? ReportsToOrganizer { get; set; }

    public virtual Activity? GameActivity { get; set; }

    public virtual IdCardTemplate? IdCardTemplate { get; set; }

    public virtual ICollection<ScheduleSignup> Signups { get; set; } = new List<ScheduleSignup>();
    public virtual ICollection<JuniorSignupGroupWish> JuniorGroupWishes { get; set; } = [];

    public virtual ICollection<ParticipantTicket> Tickets { get; set; } = new List<ParticipantTicket>();

    public virtual ICollection<Payment> Payments { get; set; } = new List<Payment>();

    public virtual ICollection<ParticipantFood> Foods { get; set; } = new List<ParticipantFood>();

    public virtual ICollection<ParticipantWearOrder> WearOrders { get; set; } = new List<ParticipantWearOrder>();

    public virtual ICollection<ParticipantHeroAvailability> HeroAvailability { get; set; } =
        new List<ParticipantHeroAvailability>();
}
