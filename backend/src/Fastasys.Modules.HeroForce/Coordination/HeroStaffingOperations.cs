using Fastasys.ApiService.Modules.HeroForce.Domain;
using Fastasys.ApiService.Modules.HeroForce.Shifts;
using Fastasys.Modules.HeroForce.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Modules.HeroForce.Coordination;

public interface IHeroStaffingOperations
{
    Task<HeroShiftWriteResult> Create(StaffingRequestInput input, Func<int, CancellationToken, Task<bool>> areaActive, CancellationToken ct);
    Task<HeroShiftWriteResult> Update(int id, StaffingRequestInput input, Func<int, CancellationToken, Task<bool>> areaActive, CancellationToken ct);
    Task<HeroShiftWriteResult> Delete(int id, int revision, CancellationToken ct);
    Task<HeroShiftWriteResult> Plan(int id, PlanStaffingRequest input, CancellationToken ct);
}

internal sealed class HeroStaffingOperations(HeroDbContext db) : IHeroStaffingOperations
{
    public async Task<HeroShiftWriteResult> Create(StaffingRequestInput input, Func<int, CancellationToken, Task<bool>> areaActive, CancellationToken ct)
    {
        if (!ValidValues(input) || !await areaActive(input.OrganizerAreaId, ct))
            return new(HeroShiftWriteStatus.Invalid, "invalidRequest");
        var request = new HeroStaffingRequest();
        Apply(request, input);
        db.HeroStaffingRequests.Add(request);
        await db.SaveChangesAsync(ct);
        return new(HeroShiftWriteStatus.Saved);
    }

    public async Task<HeroShiftWriteResult> Update(int id, StaffingRequestInput input, Func<int, CancellationToken, Task<bool>> areaActive, CancellationToken ct)
    {
        var request = await db.HeroStaffingRequests.FindAsync([id], ct);
        if (request is null)
            return new(HeroShiftWriteStatus.NotFound);
        if (request.Revision != input.Revision)
            return new(HeroShiftWriteStatus.Conflict, "retry");
        if (!ValidValues(input) || (input.OrganizerAreaId != request.OrganizerAreaId && !await areaActive(input.OrganizerAreaId, ct)))
            return new(HeroShiftWriteStatus.Invalid, "invalidRequest");
        Apply(request, input);
        try
        {
            await db.SaveChangesAsync(ct);
            return new(HeroShiftWriteStatus.Saved);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(HeroShiftWriteStatus.Conflict, "retry");
        }
    }

    public async Task<HeroShiftWriteResult> Delete(int id, int revision, CancellationToken ct)
    {
        var request = await db.HeroStaffingRequests.FindAsync([id], ct);
        if (request is null)
            return new(HeroShiftWriteStatus.NotFound);
        if (request.Revision != revision)
            return new(HeroShiftWriteStatus.Conflict, "retry");
        if (await db.HeroForceShifts.AnyAsync(shift => shift.StaffingRequestId == id, ct))
            return new(HeroShiftWriteStatus.Conflict, "requestPlanned");
        db.HeroStaffingRequests.Remove(request);
        try
        {
            await db.SaveChangesAsync(ct);
            return new(HeroShiftWriteStatus.Saved);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(HeroShiftWriteStatus.Conflict, "retry");
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            return new(HeroShiftWriteStatus.Conflict, "requestPlanned");
        }
    }

    public async Task<HeroShiftWriteResult> Plan(int id, PlanStaffingRequest input, CancellationToken ct)
    {
        // Lock the request for the entire copy operation, so a concurrent edit/delete cannot create a stale plan.
        await using var tx = await PostgresWriteLock.AcquireAsync(db, $"""SELECT 1 FROM "HeroStaffingRequests" WHERE "Id" = {id} FOR UPDATE""", ct);
        var request = await db.HeroStaffingRequests.FindAsync([id], ct);
        if (request is null)
            return new(HeroShiftWriteStatus.NotFound);
        if (request.Revision != input.Revision)
            return new(HeroShiftWriteStatus.Conflict, "retry");
        if (input.Capacity is < 1 or > 200)
            return new(HeroShiftWriteStatus.Invalid);
        var category = await HeroShiftCategory.FindOrCreateAsync(db, input.CategoryId, ct);
        if (category is null) return new(HeroShiftWriteStatus.NotFound);
        db.HeroForceShifts.Add(new HeroForceShift
        {
            StaffingRequestId = id,
            UsesTaskStart = true,
            Category = category,
            Title = request.Title,
            Description = request.Description,
            MeetingPlace = request.MeetingPlace,
            StartTime = request.StartTime,
            EndTime = request.EndTime,
            MaxParticipants = input.Capacity,
        });
        try
        {
            await db.SaveChangesAsync(ct);
            if (tx is not null)
                await tx.CommitAsync(ct);
            return new(HeroShiftWriteStatus.Saved);
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return new(HeroShiftWriteStatus.Conflict, "retry");
        }
    }

    private static bool ValidValues(StaffingRequestInput input) =>
        HeroShiftTiming.IsValid(input.Start.UtcDateTime, input.End.UtcDateTime)
        && input.RequestedParticipants is >= 1 and <= 200
        && input.Title?.Trim().Length is >= 1 and <= 120
        && input.Description?.Trim().Length is >= 1 and <= 500
        && input.MeetingPlace?.Trim().Length is >= 1 and <= 120;

    private static void Apply(HeroStaffingRequest request, StaffingRequestInput input)
    {
        request.OrganizerAreaId = input.OrganizerAreaId;
        request.Title = input.Title.Trim();
        request.Description = input.Description.Trim();
        request.MeetingPlace = input.MeetingPlace.Trim();
        request.StartTime = input.Start.UtcDateTime;
        request.EndTime = input.End.UtcDateTime;
        request.RequestedParticipants = input.RequestedParticipants;
        request.Revision++;
    }
}
