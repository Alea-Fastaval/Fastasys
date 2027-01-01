using Fastasys.ApiService.Conventions;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Fastasys.ApiService.Modules.Signup.Forms;

/// <summary>
/// What the public signup reads, as the previous system's SignupApiModel gave it (getAllPages, getPage, getConfig): the pages, with
/// the late signup's limits, and the main config module with the values the signup needs from the rest of the system.
/// The documents keep the previous system's JSON shape, since the form and its settings are stored in it.
/// </summary>
public static class SignupPublicContent
{
    public const string MainConfigKey = "main";
    public const string ActivitiesConfigKey = "activities";
    public const string HeroConfigKey = "hero";
    public const string JuniorPageKey = "junior";
    public const string RetiredOwnGameKey = "game_id";

    public static bool IsLateRestrictedPage(string key, SignupPageDefinition? definition = null) =>
        key is "activity" or "food" or "wear" or JuniorPageKey
        || definition?.Sections?.Any(section => section.Module is "activities" or "food" or "wear") == true;

    // PHP date('M'): the English month names
    private static readonly string[] EnglishMonths =
    [
        "Jan",
        "Feb",
        "Mar",
        "Apr",
        "May",
        "Jun",
        "Jul",
        "Aug",
        "Sep",
        "Oct",
        "Nov",
        "Dec",
    ];

    /// <summary>
    /// The pages the page list leaves out (getAllPages): during the late signup, the pages in main's
    /// main_signup_only.pages, and the junior page until the junior signup opens. The previous system's admin editor asked for every
    /// page with "?config=true"; Fastasys's editor has its own endpoint, so that parameter isn't ported.
    /// </summary>
    public static IReadOnlySet<string> HiddenPages(JsonObject? mainConfig, bool isLate, bool isJuniorOpen, IReadOnlyDictionary<string, SignupPageDefinition>? definitions = null)
    {
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        if (isLate)
        {
            // These orders and activity wishes must be planned at the ordinary deadline, independent of designer configuration.
            hidden.UnionWith(["activity", "food", "wear", JuniorPageKey]);
            if (definitions != null)
                hidden.UnionWith(definitions.Where(page => IsLateRestrictedPage(page.Key, page.Value)).Select(page => page.Key));
        }
        if (isLate && MainSignupOnly(mainConfig, "pages") is JsonArray pages)
        {
            foreach (var page in pages)
            {
                if (page is JsonValue value && value.TryGetValue<string>(out var key))
                {
                    hidden.Add(key);
                }
            }
        }

        if (!isJuniorOpen)
        {
            hidden.Add(JuniorPageKey);
        }

        return hidden;
    }

    /// <summary>
    /// A page as the signup gets it (getPage): during the late signup, main's main_signup_only.items and .options for the
    /// page are added as disabled_items and disabled_options, at the end like PHP adds them. Every page can be read, also
    /// the ones the page list leaves out, as in the previous system.
    /// </summary>
    public static JsonObject PageForSignup(string key, string definition, JsonObject? mainConfig, bool isLate)
    {
        var page =
            JsonNode.Parse(definition) as JsonObject
            ?? throw new System.Text.Json.JsonException("A signup page must be a JSON object");
        // This was an author's own game, not a signup wish. Hide it in both the
        // live form and staff preview, even in already stored page definitions.
        if (page["sections"] is JsonArray sections)
        {
            foreach (var section in sections.OfType<JsonObject>())
            {
                if (section["items"] is not JsonArray fields) continue;
                foreach (var item in fields.OfType<JsonObject>()
                    .Where(item => item["infosys_id"] is JsonValue field
                        && field.TryGetValue<string>(out var key)
                        && key == RetiredOwnGameKey)
                    .ToArray())
                {
                    fields.Remove(item);
                }
                if (isLate && key == "practical")
                {
                    // The stored form has an informational option for a future Junior opening and capacity messages.
                    // Once the ordinary deadline has passed, neither is an accurate alternative to the late-signup notice.
                    foreach (var item in fields.OfType<JsonObject>().Where(item => item["text_id"] is JsonValue textId
                        && textId.TryGetValue<string>(out var id) && id is "practical-junior-reserve-text" or "practical-junior-closed-text").ToArray())
                        fields.Remove(item);
                    foreach (var item in fields.OfType<JsonObject>().Where(item => item["infosys_id"] is JsonValue field
                        && field.TryGetValue<string>(out var id) && id == "participant"))
                    {
                        if (item["options"] is not JsonArray participantOptions) continue;
                        foreach (var option in participantOptions.OfType<JsonObject>().Where(option => option["value"] is JsonValue value
                            && value.TryGetValue<string>(out var id) && id.Length == 0).ToArray())
                            participantOptions.Remove(option);
                    }
                }
            }
        }

        if (!isLate)
        {
            return page;
        }

        // PHP isset() is false for a missing key and for null
        if (MainSignupOnly(mainConfig, "items") is JsonObject items && items[key] is { } disabledItems)
        {
            page["disabled_items"] = disabledItems.DeepClone();
        }

        if (MainSignupOnly(mainConfig, "options") is JsonObject options && options[key] is { } disabledOptions)
        {
            page["disabled_options"] = disabledOptions.DeepClone();
        }

        if (key == "practical")
        {
            if (page["disabled_options"] is not JsonObject disabled)
                page["disabled_options"] = disabled = new JsonObject();
            if (disabled["participant"] is not JsonArray participants)
                disabled["participant"] = participants = new JsonArray();
            if (!participants.Any(value => value is JsonValue entry && entry.TryGetValue<string>(out var option) && option == "Juniordeltager"))
                participants.Add("Juniordeltager");
        }
        return page;
    }

    /// <summary>The values getConfig('main') adds to the stored module</summary>
    public sealed record MainConfigValues
    {
        public DateOnly? SignupEnd { get; init; }
        public DateOnly? PayByDay { get; init; }
        public DateOnly? ConventionStart { get; init; }
        public bool IsJuniorSignupOpen { get; init; }

        // Danish wall-clock time (Convention:JuniorSignupStart)
        public DateTime? JuniorSignupStart { get; init; }

        public IReadOnlyList<(int Id, string Danish, string? English)> OrganizerAreas { get; init; } = [];
        public IReadOnlyList<(string Code, string Danish, string English)> Countries { get; init; } = [];
        public int FinancialSupportCount { get; init; }
        public int JuniorParticipantCount { get; init; }
        public int JuniorReserveCount { get; init; }
        public int BusTicketCount { get; init; }

        // null when there isn't exactly one bank fee type; the previous system then left the key out
        public int? BankFee { get; init; }
    }

    /// <summary>
    /// getConfig('main'): the stored module with the computed values added after its own keys, in the previous system's order and
    /// shape. Dates are "yyyy-mm-dd", or null while they aren't configured. The previous system's no_edit key, the computed keys
    /// listed for its own config editor, isn't ported: Fastasys's editor reads the stored module.
    /// </summary>
    public static JsonObject MainConfig(string definition, MainConfigValues values)
    {
        var config = SignupFormJson.ParseConfig(definition);

        config["signup_end"] = DateText(values.SignupEnd);
        config["paybyday"] = DateText(values.PayByDay);
        config["con_start"] = DateText(values.ConventionStart);
        config["junior_signup_open"] = values.IsJuniorSignupOpen;
        config["text_replacement"] = new JsonObject
        {
            ["junior_signup_time"] = values.JuniorSignupStart is { } junior
                ? new JsonObject { ["en"] = EnglishSignupTime(junior), ["da"] = DanishSignupTime(junior) }
                : null,
        };
        config["autocomplete"] = new JsonObject
        {
            // Keyed by id or code, as PHP's json_encode wrote the arrays
            ["organizer_categories"] = Keyed(
                values.OrganizerAreas.Select(area =>
                    (
                        area.Id.ToString(CultureInfo.InvariantCulture),
                        new JsonObject
                        {
                            ["en"] = area.English,
                            ["da"] = area.Danish,
                            ["id"] = area.Id,
                        }
                    )
                )
            ),
            ["countries"] = Keyed(
                values.Countries.Select(country =>
                    (
                        country.Code,
                        new JsonObject
                        {
                            ["en"] = country.English,
                            ["da"] = country.Danish,
                            ["code"] = country.Code,
                        }
                    )
                )
            ),
        };
        config["current_financial_support"] = values.FinancialSupportCount;
        var capacity = new JuniorCapacity(values.JuniorParticipantCount, values.JuniorReserveCount);
        var juniorPlaces = NumberOf(config["max_junior_tickets"]);
        config["current_junior_participants"] = capacity.DirectAdmissionCount(juniorPlaces);
        config["junior_closed"] = capacity.Closed(juniorPlaces, NumberOf(config["max_junior_reserve"]));
        config["current_bus_tickets"] = values.BusTicketCount;
        if (values.BankFee is { } bankFee)
        {
            config["bank_fee"] = bankFee;
        }

        return config;
    }

    /// <summary>
    /// The convention day a run belongs to (getActivities): the Danish date it starts on, or the day before when it
    /// starts before day_cutoff o'clock, so a run late at night is listed with the evening before. The previous system used the
    /// weekday's number; Fastasys uses the date.
    /// </summary>
    public static DateOnly ConventionDay(DateTime startUtc, int dayCutoff)
    {
        var local = ConventionTime.LocalFromUtc(DateTime.SpecifyKind(startUtc, DateTimeKind.Utc));
        var day = DateOnly.FromDateTime(local);
        return local.Hour < dayCutoff ? day.AddDays(-1) : day;
    }

    /// <summary>
    /// A whole number from a config value: a number, or a text of digits as the previous system's editor saved them. Anything else
    /// is 0, like PHP's arithmetic with null.
    /// </summary>
    public static int NumberOf(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return 0;
        }

        if (value.TryGetValue<int>(out var number))
        {
            return number;
        }

        return
            value.TryGetValue<string>(out var text)
            && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0;
    }

    // PHP date('M jS \a\t g:i a'), e.g. "Jan 15th at 7:00 pm"
    public static string EnglishSignupTime(DateTime time)
    {
        var hour = time.Hour % 12 == 0 ? 12 : time.Hour % 12;
        return $"{EnglishMonths[time.Month - 1]} {time.Day}{OrdinalSuffix(time.Day)} at {hour}:{time.Minute:00} {(time.Hour < 12 ? "am" : "pm")}";
    }

    // PHP date('j/n \k\l. G:i'), e.g. "15/1 kl. 19:00"
    public static string DanishSignupTime(DateTime time) => $"{time.Day}/{time.Month} kl. {time.Hour}:{time.Minute:00}";

    // PHP date('S')
    private static string OrdinalSuffix(int day) =>
        day is 11 or 12 or 13
            ? "th"
            : (day % 10) switch
            {
                1 => "st",
                2 => "nd",
                3 => "rd",
                _ => "th",
            };

    private static JsonNode? MainSignupOnly(JsonObject? mainConfig, string name) =>
        mainConfig?["main_signup_only"] is JsonObject signupOnly ? signupOnly[name] : null;

    private static string? DateText(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static JsonObject Keyed(IEnumerable<(string Key, JsonObject Value)> entries)
    {
        var result = new JsonObject();
        foreach (var (key, value) in entries)
        {
            result[key] = value;
        }

        return result;
    }
}
