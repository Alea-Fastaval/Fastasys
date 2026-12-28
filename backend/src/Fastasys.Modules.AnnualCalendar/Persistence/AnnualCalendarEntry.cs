using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.AnnualCalendar.Persistence;

[Table("annual_calendar_entries")]
[Index(nameof(Year), nameof(IsPublic), nameof(StartDate))]
internal sealed class AnnualCalendarEntry
{
    public int Id { get; set; }
    public int Year { get; set; }
    [MaxLength(160)]
    public string TitleDa { get; set; } = "";
    [MaxLength(160)]
    public string? TitleEn { get; set; }
    [MaxLength(1200)]
    public string? DescriptionDa { get; set; }
    [MaxLength(1200)]
    public string? DescriptionEn { get; set; }
    [MaxLength(20)]
    public string Category { get; set; } = "";
    public DateOnly StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public TimeOnly? StartTime { get; set; }
    public bool IsPublic { get; set; }
    [ConcurrencyCheck]
    public Guid Stamp { get; set; }
}
