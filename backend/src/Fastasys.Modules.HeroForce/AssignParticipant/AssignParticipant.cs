using Fastasys.ApiService.Modules.HeroForce.Coordination;
using Fastasys.ApiService.Modules.HeroForce.Domain;
using Fastasys.Modules.HeroForce.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Modules.HeroForce.AssignParticipant;

public enum AssignmentOutcome
{
    Assigned,
    NotFound,
    Full,
    Overlap,
    NotAttending,
    Retry,
}

public interface AssignParticipant
{
    Task<AssignmentOutcome> ExecuteAsync(int shiftId, int participantId, CancellationToken ct);
}

internal sealed class AssignParticipantOperations(IHeroProgrammeFacts facts, HeroShiftContextScope contexts, TimeProvider clock) : AssignParticipant
{
    public async Task<AssignmentOutcome> ExecuteAsync(int shiftId, int participantId, CancellationToken ct)
    {
        await using var tx = await facts.BeginAsync(ct);
        await using var db = await contexts.EnlistAsync(tx, ct);
        try
        {
            var shift = await db.HeroForceShifts.AsNoTracking().SingleOrDefaultAsync(s => s.Id == shiftId, ct);
            if (shift is null)
                return AssignmentOutcome.NotFound;
            if (!await facts.IsActiveAsync(participantId, ct))
                return AssignmentOutcome.NotFound;
            var alreadyAssigned = await db.HeroForceShiftParticipants.AnyAsync(
                a => a.ShiftId == shiftId && a.ParticipantId == participantId,
                ct
            );
            if (alreadyAssigned)
                return AssignmentOutcome.Assigned;
            if (!(await facts.ReadAttendingAsync(shift.StartTime, ct, participantId)).Contains(participantId))
                return AssignmentOutcome.NotAttending;

            var assignedIds = await db.HeroForceShiftParticipants.Where(a => a.ShiftId == shiftId)
                .Select(a => a.ParticipantId).ToArrayAsync(ct);
            var count = await facts.CountActiveAsync(assignedIds, ct);
            if (count >= shift.MaxParticipants)
                return AssignmentOutcome.Full;

            if (await facts.HasOverlapAsync( participantId, shiftId,
                shift.UsesTaskStart ? HeroShiftTiming.Arrival(shift.StartTime) : shift.StartTime, shift.EndTime, ct))
                return AssignmentOutcome.Overlap;

            db.HeroForceShiftParticipants.Add(
                new HeroForceShiftParticipant
                {
                    ShiftId = shiftId,
                    ParticipantId = participantId,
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
