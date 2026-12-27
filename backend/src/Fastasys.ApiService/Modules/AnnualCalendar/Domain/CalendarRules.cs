namespace Fastasys.ApiService.Modules.AnnualCalendar.Domain;

internal static class CalendarRules
{
    internal static bool IsValid(int year, string titleDa, DateOnly start, DateOnly? end, string category) =>
        !string.IsNullOrWhiteSpace(titleDa) && start.Year >= year - 1 && start.Year <= year
        && !(end < start) && !(end?.Year > year)
        && category is "deadline" or "signup" or "festival" or "planning";
}
