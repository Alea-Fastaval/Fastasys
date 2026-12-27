using Fastasys.ApiService.Modules.HeroForce.Contracts;

namespace Fastasys.ApiService.Modules.HeroForce.Domain;

/// <summary>The rules of when a participant can help the hero force.</summary>
public static class HeroAvailabilityRules
{
    // By day and time of day, then any category before the categories by id. The previous system has no ORDER BY and got its
    // primary key's text order, which put "12-17" and "17-24" before "7-12" (fixed 2026-11-26).
    public static IOrderedEnumerable<T> Order<T>(
        IEnumerable<T> rows,
        Func<T, DateOnly> date,
        Func<T, HeroPeriod> period,
        Func<T, int?> categoryId
    ) => rows.OrderBy(date).ThenBy(period).ThenBy(r => categoryId(r) == null ? 0 : 1).ThenBy(r => categoryId(r) ?? 0);
    // Returns whether the posted periods are valid and, if not, why. Invalid input is expected, so it never throws.
    // currentDates are the days the participant has periods on already; they can stay outside the convention's days.
    public static (bool IsValid, string Error) Validate(
        IReadOnlyList<HeroAvailabilityFieldsDto> availability,
        IReadOnlySet<int> categoryIds,
        DateOnly? conventionStart,
        DateOnly? conventionEnd,
        IReadOnlySet<DateOnly> currentDates
    )
    {
        foreach (var period in availability)
        {
            if (period.Date is not { } date)
                return (false, "A period needs a day");
            if (period.Period is not { } part || !Enum.IsDefined(part))
                return (false, "A period needs a part of the day");
            if (period.CategoryId is { } categoryId && !categoryIds.Contains(categoryId))
                return (false, "Unknown hero force category");

            // Without the dates in the configuration the day can't be checked
            if (
                !currentDates.Contains(date)
                && conventionStart is { } start
                && conventionEnd is { } end
                && (date < start || date > end)
            )
            {
                return (false, "A period must be on one of the convention's days");
            }
        }

        return (true, string.Empty);
    }
}
