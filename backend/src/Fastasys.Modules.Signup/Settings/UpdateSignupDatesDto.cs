namespace Fastasys.ApiService.Modules.Signup.Settings;

public record UpdateSignupDatesDto
{
    public required int Revision { get; init; }
    public required DateTime? SignupStartLocal { get; init; }
    public required DateOnly? SignupEnd { get; init; }
    public required DateTime? JuniorSignupStartLocal { get; init; }
    public required DateOnly? ConventionStart { get; init; }
    public required DateOnly? ConventionEnd { get; init; }
    public required DateOnly? PayByDay { get; init; }
}
