using Fastasys.ApiService.Modules.Tickets.Contracts;

namespace Fastasys.ApiService.Modules.Tickets.Domain;

public record TicketTypeDraft(string? Name, int? Price, DateOnly? Day, TicketKind? Kind, int? TicketCategoryId,
    bool IsAllConvention, TicketAgeGroup? AgeGroup);

public static class TicketTypeRules
{
    public const int MaxNameLength = 64;

    // Whether a type is for one day of its own, picked in the form's "Dag". A partout type is for the whole convention,
    // and an Alea membership isn't for a day at all, so they get the convention's first day (agreed 2026-11-25).
    public static bool HasOwnDay(TicketKind kind, bool isAllConvention) =>
        !isAllConvention && kind != TicketKind.AleaMembership;

    // Returns whether the form fields are valid and, if not, why. Invalid input is expected, so it never throws.
    // currentDay is the day of the type being updated.
    public static (bool IsValid, string Error) Validate(
        TicketTypeDraft dto,
        DateOnly? conventionStart, DateOnly? conventionEnd,
        DateOnly? currentDay = null
    )
    {
        // The previous system refuses a type that PHP's empty() calls empty, which includes "0"
        if (string.IsNullOrEmpty(dto.Name) || dto.Name == "0")
            return (false, "Type is required");
        if (dto.Name.Length > MaxNameLength)
            return (false, $"Type can be at most {MaxNameLength} characters");

        // The previous system's create form takes digits only (ctype_digit): whole kroner, 0 or more. Its edit form took anything
        // and stored text or an empty price as 0; it is checked like create (fixed 2026-11-24).
        if (dto.Price is null or < 0)
            return (false, "Price must be a whole number of 0 or more");

        if (dto.Kind is not { } kind || !Enum.IsDefined(kind))
            return (false, "Unknown kind");

        if (dto.TicketCategoryId is { } categoryId && (categoryId <= 0 || kind != TicketKind.Other))
            return (false, "Custom categories are only available for other tickets");

        if (dto.AgeGroup is { } ageGroup && !Enum.IsDefined(ageGroup))
            return (false, "Unknown age group");

        // The previous system turned an empty or unreadable start into 1 January 1970 (fixed 2026-11-24)
        var hasOwnDay = HasOwnDay(kind, dto.IsAllConvention);
        if (DayToStore(dto, conventionStart, currentDay) is not { } day)
        {
            return hasOwnDay ? (false, "Day is required") : (false, "The convention's first day is not configured");
        }

        // The day is picked from the convention's days (agreed 2026-11-25; the previous system's date picker only suggested them).
        // A type keeps a day outside them when it isn't changed. Without the dates in the configuration it can't be
        // checked.
        if (
            hasOwnDay
            && conventionStart is { } start
            && conventionEnd is { } end
            && (day < start || day > end)
            && day != currentDay
        )
        {
            return (false, "Day must be one of the convention's days");
        }

        return (true, string.Empty);
    }

    // The day to store. A type without a day of its own (partout, or an Alea membership; see HasOwnDay) gets the
    // convention's first day, whatever was sent, like the previous system's partout types had (agreed 2026-11-25; the form hides
    // "Dag" for it). Without that date in the configuration it keeps its day, or takes the one sent. null when there is
    // no day to store.
    public static DateOnly? DayToStore(
        TicketTypeDraft dto,
        DateOnly? conventionStart,
        DateOnly? currentDay = null
    ) =>
        HasOwnDay(dto.Kind ?? TicketKind.Entrance, dto.IsAllConvention)
            ? dto.Day
            : conventionStart ?? currentDay ?? dto.Day;

}
