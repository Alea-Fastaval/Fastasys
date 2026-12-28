using Fastasys.ApiService.Modules.HeroForce.Coordination;
using Fastasys.ApiService.Modules.HeroForce.Domain;
using Fastasys.Modules.HeroForce.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Modules.HeroForce.Shifts;

public enum HeroShiftWriteStatus { Saved, Invalid, NotFound, Conflict }
public sealed record HeroShiftWriteResult(HeroShiftWriteStatus Status, string? Error = null, HeroForceShiftDto? Value = null);

public interface IHeroShiftOperations
{
    Task<HeroShiftWriteResult> CreateLegacyAsync(CreateHeroForceShiftDto dto);
    Task<HeroShiftWriteResult> CreateCoordinatedAsync(CreateCoordinatedHeroShift request, CancellationToken ct);
    Task UnassignAsync(int shiftId, int participantId, CancellationToken ct);
}

internal sealed class HeroShiftOperations(HeroDbContext db) : IHeroShiftOperations
{
    public async Task<HeroShiftWriteResult> CreateLegacyAsync(CreateHeroForceShiftDto dto)
    {
        if (!HeroShiftTiming.IsValid(dto.StartTime, dto.EndTime) || dto.MaxParticipants is < 1 or > 200 || dto.MeetingPlace?.Length > 120)
            return new(HeroShiftWriteStatus.Invalid);
        var category = await db.HeroForceCategories.FindAsync(dto.CategoryId);
        if (category == null)
            return new(HeroShiftWriteStatus.Invalid, "Invalid category ID");

        var shift = new HeroForceShift
        {
            CategoryId = dto.CategoryId,
            Title = dto.Title,
            Description = dto.Description,
            StartTime = dto.StartTime,
            EndTime = dto.EndTime,
            MaxParticipants = dto.MaxParticipants,
            UsesTaskStart = true,
            MeetingPlace = dto.MeetingPlace?.Trim() ?? string.Empty,
        };

        db.HeroForceShifts.Add(shift);
        await db.SaveChangesAsync();

        return new(HeroShiftWriteStatus.Saved, Value:
            new HeroForceShiftDto(
                shift.Id,
                shift.CategoryId,
                category.Name,
                shift.Title,
                shift.Description,
                shift.StartTime,
                shift.EndTime,
                shift.MaxParticipants,
                0
            )
        );

    }

    public async Task<HeroShiftWriteResult> CreateCoordinatedAsync(CreateCoordinatedHeroShift request, CancellationToken ct)
    {
        var title = request.Title.Trim();
        if (!HeroShiftTiming.IsValid(request.Start.UtcDateTime, request.End.UtcDateTime) || request.Capacity is < 1 or > 200 || title.Length is < 1 or > 120)
            return new(HeroShiftWriteStatus.Invalid);
        var category = await HeroShiftCategory.FindOrCreateAsync(db, request.CategoryId, ct);
        if (category is null) return new(HeroShiftWriteStatus.NotFound);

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
            return new(HeroShiftWriteStatus.Conflict, "retry");
        }
        return new(HeroShiftWriteStatus.Saved);
    }

    public async Task UnassignAsync(int shiftId, int participantId, CancellationToken ct)
    {
        var assignment = await db.HeroForceShiftParticipants.FindAsync([shiftId, participantId], ct);
        if (assignment is null)
            return;
        db.HeroForceShiftParticipants.Remove(assignment);
        await db.SaveChangesAsync(ct);
        return;
    }
}
