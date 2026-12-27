namespace Fastasys.ApiService.Modules.Activities.Contracts;

public static class ActivitySignupRules
{
    public static bool CanWish(RunSeatRole role, int gameMastersPerTeam) => role == RunSeatRole.Player || gameMastersPerTeam > 0;

    public static bool Overlaps(DateTime aStart, DateTime aEnd, DateTime bStart, DateTime bEnd) =>
        (aStart >= bStart && aStart < bEnd)
        || (aEnd > bStart && aEnd <= bEnd)
        || (aStart < bStart && aEnd > bEnd);
}
