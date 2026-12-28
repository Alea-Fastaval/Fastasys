using System.ComponentModel.DataAnnotations;

namespace Fastasys.Modules.AnnualCalendar.Contracts;

public sealed record AnnualCalendarInput(
    [Range(2000, 2100)] int Year,
    [Required, StringLength(160)] string TitleDa,
    [StringLength(160)] string? TitleEn,
    [StringLength(1200)] string? DescriptionDa,
    [StringLength(1200)] string? DescriptionEn,
    [Required, RegularExpression("^(deadline|signup|festival|planning)$")] string Category,
    DateOnly StartDate,
    DateOnly? EndDate,
    TimeOnly? StartTime,
    bool IsPublic = false,
    Guid? Stamp = null
);

public sealed record AnnualCalendarEntryDto(
    int Id,
    int Year,
    string TitleDa,
    string? TitleEn,
    string? DescriptionDa,
    string? DescriptionEn,
    string Category,
    DateOnly StartDate,
    DateOnly? EndDate,
    TimeOnly? StartTime,
    bool IsPublic,
    Guid Stamp
);

public sealed record PublicAnnualCalendarEntry(
    int Id,
    string TitleDa,
    string? TitleEn,
    string? DescriptionDa,
    string? DescriptionEn,
    string Category,
    DateOnly StartDate,
    DateOnly? EndDate,
    TimeOnly? StartTime
);

public enum CalendarWriteStatus { Saved, Deleted, Conflict, NotFound, Invalid }
public sealed record CalendarWriteResult(CalendarWriteStatus Status, AnnualCalendarEntryDto? Entry = null);

public interface IAnnualCalendarEntries
{
    Task<AnnualCalendarEntryDto[]> ListAsync(int? year, CancellationToken ct);
    Task<PublicAnnualCalendarEntry[]> ListPublishedAsync(int? year, CancellationToken ct);
    Task<CalendarWriteResult> SaveAsync(int? id, AnnualCalendarInput input, int? activeYear, bool canPublish, CancellationToken ct);
    Task<CalendarWriteResult> DeleteAsync(int id, int? year, Guid stamp, CancellationToken ct);
}
