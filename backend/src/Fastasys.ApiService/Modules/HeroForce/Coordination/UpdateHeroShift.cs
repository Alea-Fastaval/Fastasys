using System.ComponentModel.DataAnnotations;
using System.Data;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Modules.HeroForce.Coordination;

public sealed record HeroShiftValues(
    int? CategoryId,
    string Title,
    DateTimeOffset Start,
    DateTimeOffset End,
    int Capacity
);

public sealed record UpdateHeroShiftRequest([Required] HeroShiftValues Expected, [Required] HeroShiftValues Shift);

public enum ShiftUpdateOutcome { Updated, NotFound, Invalid, Full, Overlap, Retry }

public sealed class UpdateHeroShift(FastasysDbContext db, IActivityBusyPeriods busyPeriods, IParticipantEligibility participants)
{
    public async Task<ShiftUpdateOutcome> ExecuteAsync(int shiftId, UpdateHeroShiftRequest request, CancellationToken ct)
    {
        var input = request.Shift;
        var title = input.Title?.Trim() ?? string.Empty;
        if (input.End <= input.Start || input.Capacity is < 1 or > 200 || title.Length is < 1 or > 120)
            return ShiftUpdateOutcome.Invalid;

        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct)
            : null;
        try
        {
            var shift = await db.HeroForceShifts.Include(s => s.Category).SingleOrDefaultAsync(s => s.Id == shiftId, ct);
            if (shift is null)
                return ShiftUpdateOutcome.NotFound;

            var current = new HeroShiftValues(shift.Category.AvailabilityCategoryId, shift.Title,
                new DateTimeOffset(shift.StartTime, TimeSpan.Zero), new DateTimeOffset(shift.EndTime, TimeSpan.Zero), shift.MaxParticipants);
            if (current != request.Expected)
                return ShiftUpdateOutcome.Retry;
            if (input.CategoryId is null && current.CategoryId is not null)
                return ShiftUpdateOutcome.Invalid;

            var assignedIds = await db.HeroForceShiftParticipants.Where(a => a.ShiftId == shiftId)
                .Select(a => a.ParticipantId).ToArrayAsync(ct);
            if (await participants.CountActiveAsync(assignedIds, ct) > input.Capacity)
                return ShiftUpdateOutcome.Full;

            var start = input.Start.UtcDateTime;
            var end = input.End.UtcDateTime;
            if (start != shift.StartTime || end != shift.EndTime)
            {
                foreach (var id in assignedIds)
                {
                    if (!await participants.IsActiveAsync(id, ct))
                        continue;
                    if (await db.HeroForceShiftParticipants.AnyAsync(a => a.ParticipantId == id && a.ShiftId != shiftId
                        && a.Shift.StartTime < end && start < a.Shift.EndTime, ct)
                        || (await busyPeriods.ReadActivePrimaryAsync(id, ct)).Any(p => p.Start < end && start < p.End))
                        return ShiftUpdateOutcome.Overlap;
                }
            }

            // Preserve a legacy category without an availability link unless the manager explicitly changes it.
            if (input.CategoryId is { } categoryId && categoryId != current.CategoryId)
            {
                var taskCategory = await db.HeroTaskCategories.FindAsync([categoryId], ct);
                if (taskCategory is null)
                    return ShiftUpdateOutcome.NotFound;
                shift.Category = await db.HeroForceCategories.SingleOrDefaultAsync(c => c.AvailabilityCategoryId == categoryId, ct)
                    ?? new HeroForceCategory { Name = taskCategory.NameDanish, AvailabilityCategory = taskCategory, ColorHex = "#3f51b5" };
            }

            shift.Title = title;
            shift.StartTime = start;
            shift.EndTime = end;
            shift.MaxParticipants = input.Capacity;
            await db.SaveChangesAsync(ct);
            if (tx is not null)
                await tx.CommitAsync(ct);
            return ShiftUpdateOutcome.Updated;
        }
        catch (Exception ex) when (ex.GetBaseException() is PostgresException
        {
            SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.UniqueViolation,
        })
        {
            return ShiftUpdateOutcome.Retry;
        }
    }
}
