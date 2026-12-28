using System.ComponentModel.DataAnnotations;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.HeroForce.Domain;
using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Modules.HeroForce.Coordination;

public sealed record StaffingRequestInput(
    int OrganizerAreaId,
    [Required, StringLength(120)] string Title,
    [Required, StringLength(500)] string Description,
    [Required, StringLength(120)] string MeetingPlace,
    DateTimeOffset Start,
    DateTimeOffset End,
    [Range(1, 200)] int RequestedParticipants,
    int Revision = 0);

public sealed record PlanStaffingRequest(int CategoryId, [Range(1, 200)] int Capacity, int Revision);

[ApiController]
[Route("api/hero-force/coordination/requests")]
[Authorize(Policy = "HeroForceManagement")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class HeroStaffingRequestsController(FastasysDbContext db, IOrganizerAreaFacts areas) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Create(StaffingRequestInput input, CancellationToken ct)
    {
        if (!await IsValid(input, ct))
            return BadRequest(new { code = "invalidRequest" });
        var request = new HeroStaffingRequest();
        Apply(request, input);
        db.HeroStaffingRequests.Add(request);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, StaffingRequestInput input, CancellationToken ct)
    {
        var request = await db.HeroStaffingRequests.FindAsync([id], ct);
        if (request is null)
            return NotFound();
        if (request.Revision != input.Revision)
            return Conflict(new { code = "retry" });
        if (!ValidValues(input) || (input.OrganizerAreaId != request.OrganizerAreaId && !await areas.IsActiveAsync(input.OrganizerAreaId, ct)))
            return BadRequest(new { code = "invalidRequest" });
        Apply(request, input);
        try
        {
            await db.SaveChangesAsync(ct);
            return NoContent();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new { code = "retry" });
        }
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, [FromQuery] int revision, CancellationToken ct)
    {
        var request = await db.HeroStaffingRequests.FindAsync([id], ct);
        if (request is null)
            return NotFound();
        if (request.Revision != revision)
            return Conflict(new { code = "retry" });
        if (await db.HeroForceShifts.AnyAsync(shift => shift.StaffingRequestId == id, ct))
            return Conflict(new { code = "requestPlanned" });
        db.HeroStaffingRequests.Remove(request);
        try
        {
            await db.SaveChangesAsync(ct);
            return NoContent();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new { code = "retry" });
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            return Conflict(new { code = "requestPlanned" });
        }
    }

    [HttpPost("{id:int}/shifts")]
    public async Task<IActionResult> Plan(int id, PlanStaffingRequest input, CancellationToken ct)
    {
        // Lock the request for the entire copy operation, so a concurrent edit/delete cannot create a stale plan.
        await using var tx = await PostgresWriteLock.AcquireAsync(db, $"""SELECT 1 FROM "HeroStaffingRequests" WHERE "Id" = {id} FOR UPDATE""", ct);
        var request = await db.HeroStaffingRequests.FindAsync([id], ct);
        if (request is null)
            return NotFound();
        if (request.Revision != input.Revision)
            return Conflict(new { code = "retry" });
        if (input.Capacity is < 1 or > 200)
            return BadRequest();
        var taskCategory = await db.HeroTaskCategories.FindAsync([input.CategoryId], ct);
        if (taskCategory is null)
            return NotFound();
        var category = await db.HeroForceCategories.SingleOrDefaultAsync(row => row.AvailabilityCategoryId == input.CategoryId, ct)
            ?? new HeroForceCategory { Name = taskCategory.NameDanish, AvailabilityCategory = taskCategory, ColorHex = "#3f51b5" };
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
            return NoContent();
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Conflict(new { code = "retry" });
        }
    }

    private async Task<bool> IsValid(StaffingRequestInput input, CancellationToken ct) =>
        ValidValues(input) && await areas.IsActiveAsync(input.OrganizerAreaId, ct);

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
