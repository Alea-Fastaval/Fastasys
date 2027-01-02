namespace Fastasys.ApiService.Data.Entities;

// Read projection only; the Activities module owns the optional exception row and migration.
public sealed class ScheduleVisibility
{
    public int ScheduleId { get; set; }
    public Schedule Schedule { get; set; } = null!;
    public bool ShowInSignup { get; set; } = true;
    public bool ShowInProgramme { get; set; } = true;
    public bool SignupOnly { get; set; }
}
