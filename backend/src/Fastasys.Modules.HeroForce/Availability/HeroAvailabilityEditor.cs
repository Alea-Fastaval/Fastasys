using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Fastasys.ApiService.Modules.HeroForce.Domain;
using Fastasys.Modules.HeroForce.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.HeroForce.Availability;

public enum HeroAvailabilityWriteStatus { Saved, Invalid, Conflict }
public sealed record HeroAvailabilityWriteResult(HeroAvailabilityWriteStatus Status, string? Error = null);

public interface IHeroAvailabilityEditor
{
    Task<IReadOnlyList<HeroTaskCategoryDto>> ReadCategoriesAsync(CancellationToken ct);
    Task<HeroAvailabilityWriteResult> ReplaceAsync(int participantId, IReadOnlyList<HeroAvailabilityFieldsDto> posted, DateOnly? start, DateOnly? end, CancellationToken ct);
    Task<HeroAvailabilityWriteResult> CreateCategoryAsync(string nameDanish, string? nameEnglish, CancellationToken ct);
}

internal sealed class HeroAvailabilityEditor(HeroDbContext db) : IHeroAvailabilityEditor
{
    public async Task<IReadOnlyList<HeroTaskCategoryDto>> ReadCategoriesAsync(CancellationToken ct)
    {
        return await db
            .HeroTaskCategories.AsNoTracking()
            .OrderBy(c => c.Id)
            .Select(c => new HeroTaskCategoryDto(c.Id, c.NameDanish))
            .ToListAsync(ct);

    }

    public async Task<HeroAvailabilityWriteResult> ReplaceAsync(int participantId, IReadOnlyList<HeroAvailabilityFieldsDto> posted, DateOnly? start, DateOnly? end, CancellationToken ct)
    {
        var current = await db.ParticipantHeroAvailability.Where(a => a.ParticipantId == participantId).ToListAsync(ct);
        var categoryIds = (await db.HeroTaskCategories.Select(c => c.Id).ToListAsync(ct)).ToHashSet();
        var (isValid, error) = HeroAvailabilityRules.Validate(posted, categoryIds, start, end, current.Select(a => a.Date).ToHashSet());
        if (!isValid)
            return new(HeroAvailabilityWriteStatus.Invalid, error);

        var wanted = posted.Select(a => (a.Date!.Value, a.Period!.Value, a.CategoryId)).ToHashSet();
        db.ParticipantHeroAvailability.RemoveRange(
            current.Where(a => !wanted.Contains((a.Date, a.Period, a.CategoryId)))
        );
        foreach (var (date, period, categoryId) in wanted)
        {
            if (!current.Any(a => a.Date == date && a.Period == period && a.CategoryId == categoryId))
            {
                db.ParticipantHeroAvailability.Add(
                    new ParticipantHeroAvailability
                    {
                        ParticipantId = participantId,
                        Date = date,
                        Period = period,
                        CategoryId = categoryId,
                    }
                );
            }
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The periods were changed at the same time
            return new(HeroAvailabilityWriteStatus.Conflict, "The hero force periods were changed at the same time; try again");
        }

        return new(HeroAvailabilityWriteStatus.Saved);
    }

    public async Task<HeroAvailabilityWriteResult> CreateCategoryAsync(string nameDanish, string? nameEnglish, CancellationToken ct)
    {
        var da = nameDanish.Trim();
        var en = nameEnglish?.Trim();
        if (da.Length is < 1 or > HeroTaskCategory.MaxNameLength || en?.Length > HeroTaskCategory.MaxNameLength)
            return new(HeroAvailabilityWriteStatus.Invalid);
        if (await db.HeroTaskCategories.AnyAsync(c => c.NameDanish.ToUpper() == da.ToUpperInvariant(), ct))
            return new(HeroAvailabilityWriteStatus.Conflict, "categoryExists");

        db.HeroTaskCategories.Add(
            new HeroTaskCategory { NameDanish = da, NameEnglish = string.IsNullOrEmpty(en) ? da : en }
        );
        await db.SaveChangesAsync(ct);
        return new(HeroAvailabilityWriteStatus.Saved);
    }
}
