using System.Data;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Modules.HeroForce.AssignParticipant;

public enum AssignmentOutcome
{
    Assigned,
    NotFound,
    Full,
    Overlap,
    Retry,
}

public sealed class AssignParticipant(
    FastasysDbContext db,
    TimeProvider clock,
    IActivityBusyPeriods busyPeriods)
{
    public async Task<AssignmentOutcome> ExecuteAsync(int shiftId, int participantId, CancellationToken ct)
    {
        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct)
            : null;
        try
        {
            var shift = await db.HeroForceShifts.AsNoTracking().SingleOrDefaultAsync(s => s.Id == shiftId, ct);
            if (shift is null)
                return AssignmentOutcome.NotFound;
            var participant = await db
                .Participants.AsNoTracking()
                .SingleOrDefaultAsync(p => p.Id == participantId && !p.IsAnnulled, ct);
            if (participant is null)
                return AssignmentOutcome.NotFound;
            var alreadyAssigned = await db.HeroForceShiftParticipants.AnyAsync(
                a => a.ShiftId == shiftId && a.ParticipantId == participant.Id,
                ct
            );
            if (alreadyAssigned)
                return AssignmentOutcome.Assigned;

            var count = await (
                from a in db.HeroForceShiftParticipants
                join p in db.Participants on a.ParticipantId equals p.Id
                where a.ShiftId == shiftId && !p.IsAnnulled
                select a
            ).CountAsync(ct);
            if (count >= shift.MaxParticipants)
                return AssignmentOutcome.Full;

            var overlaps = await db.HeroForceShiftParticipants.AnyAsync(
                a =>
                    a.ParticipantId == participant.Id
                    && a.Shift.StartTime < shift.EndTime
                    && shift.StartTime < a.Shift.EndTime,
                ct
            );
            var periods = await busyPeriods.ReadActivePrimaryAsync(participant.Id, ct);
            if (
                overlaps
                || periods.Any(s => s.Start < shift.EndTime && shift.StartTime < s.End)
            )
                return AssignmentOutcome.Overlap;

            db.HeroForceShiftParticipants.Add(
                new HeroForceShiftParticipant
                {
                    ShiftId = shiftId,
                    ParticipantId = participant.Id,
                    SignedUpAt = clock.GetUtcNow().UtcDateTime,
                }
            );
            await db.SaveChangesAsync(ct);
            if (tx is not null)
                await tx.CommitAsync(ct);
            return AssignmentOutcome.Assigned;
        }
        // EF may wrap a failed write in both DbUpdateException and the provider's execution-strategy exception.
        catch (Exception ex)
            when (ex.GetBaseException()
                    is PostgresException
            {
                SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.UniqueViolation,
            }
            )
        {
            return AssignmentOutcome.Retry;
        }
    }
}
