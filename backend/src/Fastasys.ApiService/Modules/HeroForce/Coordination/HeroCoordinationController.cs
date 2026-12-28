using System.ComponentModel.DataAnnotations;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.HeroForce.AssignParticipant;
using AssignmentOperation = Fastasys.ApiService.Modules.HeroForce.AssignParticipant.AssignParticipant;
using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.HeroForce.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Modules.HeroForce.Coordination;

public sealed record CreateHeroCategory(
    [Required, StringLength(64)] string NameDanish,
    [StringLength(64)] string? NameEnglish
);

public sealed record CreateCoordinatedHeroShift(
    int CategoryId,
    [Required, StringLength(120)] string Title,
    DateTimeOffset Start,
    DateTimeOffset End,
    [Range(1, 200)] int Capacity,
    [StringLength(120)] string? MeetingPlace = null
);

public sealed record AssignHeroParticipant(int ParticipantId);

[ApiController]
[Route("api/hero-force/coordination")]
[Authorize(Policy = "HeroForceManagement")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class HeroCoordinationController(FastasysDbContext db, AssignmentOperation assignParticipant, UpdateHeroShift updateShift, IOrganizerAreaFacts areas, HeroShiftAttendance attendance, IParticipantEligibility participants) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Overview(CancellationToken ct)
    {
        var categories = await db
            .HeroTaskCategories.AsNoTracking()
            .OrderBy(c => c.NameDanish)
            .Select(c => new
            {
                c.Id,
                c.NameDanish,
                c.NameEnglish,
            })
            .ToListAsync(ct);
        var shifts = await db
            .HeroForceShifts.AsNoTracking()
            .OrderBy(s => s.StartTime)
            .ThenBy(s => s.Title)
            .Select(s => new
            {
                s.Id,
                s.Title,
                s.StartTime,
                s.EndTime,
                s.MaxParticipants,
                s.StaffingRequestId,
                s.UsesTaskStart,
                ArrivalTime = s.UsesTaskStart ? (DateTime?)s.StartTime.AddMinutes(-HeroShiftTiming.ArrivalLeadMinutes) : null,
                s.MeetingPlace,
                s.Category.AvailabilityCategoryId,
                CategoryName = s.Category.Name,
            })
            .ToListAsync(ct);

        // Only the chosen display name and numeric ID are included, never contacts or signup notes.
        var availability = await db
            .ParticipantHeroAvailability.AsNoTracking()
            .Where(a => !a.Participant.IsAnnulled)
            .OrderBy(a => a.Date)
            .ThenBy(a => a.Period)
            .ThenBy(a => a.ParticipantId)
            .Select(a => new
            {
                a.ParticipantId,
                a.Participant.FirstName,
                a.Participant.LastName,
                a.Participant.Nickname,
                a.Date,
                a.Period,
                a.CategoryId,
            })
            .ToListAsync(ct);
        var assigned = await (
            from a in db.HeroForceShiftParticipants.AsNoTracking()
            join p in db.Participants.AsNoTracking() on a.ParticipantId equals p.Id
            where !p.IsAnnulled
            select new
            {
                a.ShiftId,
                a.ParticipantId,
                p.FirstName,
                p.LastName,
                p.Nickname,
            }
        ).ToListAsync(ct);
        var requests = await db.HeroStaffingRequests.AsNoTracking().OrderBy(row => row.StartTime).ThenBy(row => row.Id)
            .Select(row => new
            {
                row.Id,
                row.OrganizerAreaId,
                row.Title,
                row.Description,
                row.MeetingPlace,
                Start = row.StartTime,
                End = row.EndTime,
                Arrival = row.StartTime.AddMinutes(-HeroShiftTiming.ArrivalLeadMinutes),
                row.RequestedParticipants,
                row.Revision,
            }).ToArrayAsync(ct);
        return Ok(
            new
            {
                Requests = requests,
                Areas = await areas.ReadAsync(null, ct),
                Categories = categories,
                Shifts = shifts,
                Availability = availability.Select(a => new
                {
                    a.ParticipantId,
                    a.Date,
                    a.Period,
                    a.CategoryId,
                    Name = Participant.DisplayName(a.FirstName, a.LastName, a.Nickname),
                }),
                Assignments = assigned.Select(a => new
                {
                    a.ShiftId,
                    a.ParticipantId,
                    Name = Participant.DisplayName(a.FirstName, a.LastName, a.Nickname),
                }),
            }
        );
    }

    [HttpPost("categories")]
    public async Task<IActionResult> CreateCategory(CreateHeroCategory request, CancellationToken ct)
    {
        var da = request.NameDanish.Trim();
        var en = request.NameEnglish?.Trim();
        if (da.Length is < 1 or > HeroTaskCategory.MaxNameLength || en?.Length > HeroTaskCategory.MaxNameLength)
            return BadRequest();
        if (await db.HeroTaskCategories.AnyAsync(c => c.NameDanish.ToUpper() == da.ToUpperInvariant(), ct))
            return Conflict(new { code = "categoryExists" });

        db.HeroTaskCategories.Add(
            new HeroTaskCategory { NameDanish = da, NameEnglish = string.IsNullOrEmpty(en) ? da : en }
        );
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPost("shifts")]
    public async Task<IActionResult> CreateShift(CreateCoordinatedHeroShift request, CancellationToken ct)
    {
        var title = request.Title.Trim();
        if (!HeroShiftTiming.IsValid(request.Start.UtcDateTime, request.End.UtcDateTime) || request.Capacity is < 1 or > 200 || title.Length is < 1 or > 120)
            return BadRequest();
        var taskCategory = await db.HeroTaskCategories.FindAsync([request.CategoryId], ct);
        if (taskCategory is null)
            return NotFound();

        var category = await db.HeroForceCategories.SingleOrDefaultAsync(
            c => c.AvailabilityCategoryId == request.CategoryId,
            ct
        );
        if (category is null)
        {
            category = new HeroForceCategory
            {
                Name = taskCategory.NameDanish,
                AvailabilityCategory = taskCategory,
                ColorHex = "#3f51b5",
            };
        }

        db.HeroForceShifts.Add(
            new HeroForceShift
            {
                Category = category,
                Title = title,
                StartTime = request.Start.UtcDateTime,
                EndTime = request.End.UtcDateTime,
                MaxParticipants = request.Capacity,
                UsesTaskStart = true,
                MeetingPlace = request.MeetingPlace?.Trim() ?? string.Empty,
            }
        );
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
            when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Conflict(new { code = "retry" });
        }
        return NoContent();
    }

    [HttpPut("shifts/{shiftId:int}")]
    public async Task<IActionResult> UpdateShift(int shiftId, UpdateHeroShiftRequest request, CancellationToken ct)
    {
        var outcome = await updateShift.ExecuteAsync(shiftId, request, ct);
        return outcome switch
        {
            ShiftUpdateOutcome.Updated => NoContent(),
            ShiftUpdateOutcome.NotFound => NotFound(),
            ShiftUpdateOutcome.Invalid => BadRequest(),
            ShiftUpdateOutcome.Full => Conflict(new { code = "capacityBelowAssigned" }),
            ShiftUpdateOutcome.Overlap => Conflict(new { code = "editOverlap" }),
            ShiftUpdateOutcome.NotAttending => Conflict(new { code = "notAttending" }),
            _ => Conflict(new { code = "retry" }),
        };
    }

    [HttpGet("shifts/{shiftId:int}/candidates")]
    public async Task<IActionResult> Candidates(int shiftId, CancellationToken ct)
    {
        var shift = await db.HeroForceShifts.AsNoTracking().SingleOrDefaultAsync(row => row.Id == shiftId, ct);
        if (shift is null)
            return NotFound();
        var ids = await attendance.ReadAsync(shift.StartTime, ct);
        var people = await participants.ReadActiveIdentitiesAsync(ids, ct);
        return Ok(people.Select(row => new { ParticipantId = row.Id, row.Name }));
    }

    [HttpPut("shifts/{shiftId:int}/assignments")]
    public async Task<IActionResult> Assign(int shiftId, AssignHeroParticipant request, CancellationToken ct)
    {
        var outcome = await assignParticipant.ExecuteAsync(shiftId, request.ParticipantId, ct);
        return outcome switch
        {
            AssignmentOutcome.Assigned => NoContent(),
            AssignmentOutcome.NotFound => NotFound(),
            AssignmentOutcome.Full => Conflict(new { code = "full" }),
            AssignmentOutcome.Overlap => Conflict(new { code = "overlap" }),
            AssignmentOutcome.NotAttending => Conflict(new { code = "notAttending" }),
            AssignmentOutcome.Retry => Conflict(new { code = "retry" }),
            _ => throw new InvalidOperationException("Unknown hero assignment outcome."),
        };
    }

    [HttpDelete("shifts/{shiftId:int}/assignments/{participantId:int}")]
    public async Task<IActionResult> Unassign(int shiftId, int participantId, CancellationToken ct)
    {
        var assignment = await db.HeroForceShiftParticipants.FindAsync([shiftId, participantId], ct);
        if (assignment is null)
            return NoContent();
        db.HeroForceShiftParticipants.Remove(assignment);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}
