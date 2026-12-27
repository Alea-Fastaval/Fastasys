using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Activities.Contracts;

namespace Fastasys.ApiService.Modules.Activities;

internal sealed class ActivityParticipantRemoval(FastasysDbContext db) : IActivityParticipantRemoval
{
    public void StageRemoval(int participantId)
    {
        db.RunSeats.RemoveRange(db.RunSeats.Where(s => s.ParticipantId == participantId));
        db.ScheduleSignups.RemoveRange(db.ScheduleSignups.Where(s => s.ParticipantId == participantId));
    }
}
