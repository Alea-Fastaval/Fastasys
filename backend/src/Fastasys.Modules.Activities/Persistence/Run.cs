using Fastasys.ApiService.Modules.Activities.Contracts;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace Fastasys.Modules.Activities.Persistence;

/// <summary>
/// A run (the previous system: hold) is one team playing a <see cref="Schedule"/> (the previous system: afvikling) of an activity.
/// A schedule can have several runs; each run has its own number and room.
/// </summary>
[Table("runs")]
internal class Run
{
    public int Id { get; set; }

    public int ScheduleId { get; set; }
    public virtual Schedule Schedule { get; set; } = null!;

    // The previous system: holdnummer, unique within the schedule
    public int Number { get; set; }

    public int RoomId { get; set; }
    public virtual ActivityRoomReference Room { get; set; } = null!;

    public virtual ICollection<RunSeat> Seats { get; set; } = new List<RunSeat>();
}

/// <summary>A participant's seat on a run (the previous system: pladser).</summary>
[Table("run_seats")]
internal class RunSeat
{
    public int RunId { get; set; }
    public virtual Run Run { get; set; } = null!;

    // The previous system: pladsnummer, counted from 1 within the run
    public int SeatNumber { get; set; }

    public RunSeatRole Role { get; set; }

    public int ParticipantId { get; set; }
    public virtual ActivityParticipantReference Participant { get; set; } = null!;
}
