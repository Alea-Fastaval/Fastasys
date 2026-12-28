using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.HeroForce.Domain;
using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Fastasys.ApiService.Workflows.Programme;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.HeroForce;

internal sealed class HeroShiftFacts(FastasysDbContext db) : IHeroAssignmentPeriods, IHeroShiftFacts
{
    public async Task<IReadOnlyList<HeroBlocker>> ReadAsync(int[] participantIds, CancellationToken ct)
    {
        var assigned = await (
            from row in db.HeroForceShiftParticipants.AsNoTracking()
            join person in db.Participants.AsNoTracking() on row.ParticipantId equals person.Id
            where participantIds.Contains(row.ParticipantId) && !person.IsAnnulled
            orderby row.ParticipantId, row.Shift.StartTime, row.ShiftId
            select new
            {
                row.ParticipantId,
                person.FirstName,
                person.LastName,
                person.Nickname,
                row.ShiftId,
                row.Shift.Title,
                row.Shift.StartTime,
                row.Shift.EndTime,
                row.Shift.UsesTaskStart,
            }).ToArrayAsync(ct);
        return assigned.Select(row => new HeroBlocker(row.ParticipantId, Participant.DisplayName(row.FirstName, row.LastName, row.Nickname),
            row.ShiftId, row.Title, row.UsesTaskStart ? HeroShiftTiming.Arrival(row.StartTime) : row.StartTime, row.EndTime)).ToArray();
    }

    public async Task<IReadOnlyList<ParticipantHeroShiftFact>> ReadParticipantShiftsAsync(int participantId, CancellationToken ct)
    {
        var assigned = await db.HeroForceShiftParticipants.AsNoTracking().Where(row => row.ParticipantId == participantId)
            .OrderBy(row => row.Shift.StartTime).ThenBy(row => row.ShiftId)
            .Select(row => new
            {
                row.Shift.Title,
                row.Shift.StartTime,
                row.Shift.EndTime,
                row.Shift.MeetingPlace,
                row.Shift.MaxParticipants,
                row.Shift.UsesTaskStart,
                Assigned = row.Shift.Participants.Count(assignment => db.Participants.Any(person =>
                    person.Id == assignment.ParticipantId && !person.IsAnnulled)),
            }).ToArrayAsync(ct);
        return assigned.Select(row => new ParticipantHeroShiftFact(row.Title, row.Assigned, row.MaxParticipants, row.StartTime,
            row.EndTime, row.UsesTaskStart ? HeroShiftTiming.Arrival(row.StartTime) : null, row.MeetingPlace)).ToArray();
    }

}
