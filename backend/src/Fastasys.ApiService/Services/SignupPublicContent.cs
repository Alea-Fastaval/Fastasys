using System.Globalization;
using System.Text.Json.Nodes;

namespace Fastasys.ApiService.Services;

/// <summary>
/// What the public signup reads, as Infosys's SignupApiModel gave it (getAllPages, getPage, getConfig): the pages, with
/// the late signup's limits, and the main config module with the values the signup needs from the rest of the system.
/// The documents keep Infosys's JSON shape, since the form and its settings are stored in it.
/// </summary>
public static class SignupPublicContent
{
    public const string MainConfigKey = "main";
    public const string ActivitiesConfigKey = "activities";
    public const string JuniorPageKey = "junior";

    private static readonly TimeZoneInfo Copenhagen = TimeZoneInfo.FindSystemTimeZoneById("Europe/Copenhagen");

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

    // Infosys's getConfig('main') listed the computed keys for its own config editor, which used the public endpoint and
    // left them out. Fastasys's editor reads the stored module, so nothing reads it; it is kept for parity.
    private static readonly string[] NoEdit =
    [
        "signup_end",
        "paybyday",
        "con_start",
        "junior_signup_open",
        "text_replacement",
        "autocomplete",
        "current_financial_support",
        "current_junior_participants",
        "junior_closed",
        "current_bus_tickets",
        "bank_fee",
    ];

    /// <summary>
    /// The pages the page list leaves out (getAllPages): during the late signup, the pages in main's
    /// main_signup_only.pages, and the junior page until the junior signup opens. Infosys's admin editor asked for every
    /// page with "?config=true"; Fastasys's editor has its own endpoint, so that parameter isn't ported.
    /// </summary>
    public static IReadOnlySet<string> HiddenPages(JsonObject? mainConfig, bool isLate, bool isJuniorOpen)
    {
        var hidden = new HashSet<string>(StringComparer.Ordinal);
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
    /// the ones the page list leaves out, as in Infosys.
    /// </summary>
    public static JsonObject PageForSignup(string key, string definition, JsonObject? mainConfig, bool isLate)
    {
        var page =
            JsonNode.Parse(definition) as JsonObject
            ?? throw new System.Text.Json.JsonException("A signup page must be a JSON object");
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
        public IReadOnlyList<(int Id, string Danish, string English)> GameTitles { get; init; } = [];
        public int FinancialSupportCount { get; init; }
        public int JuniorParticipantCount { get; init; }
        public int BusTicketCount { get; init; }

        // null when there isn't exactly one bank fee type; Infosys then left the key out
        public int? BankFee { get; init; }
    }

    /// <summary>
    /// getConfig('main'): the stored module with the computed values added after its own keys, in Infosys's order and
    /// shape. Dates are "yyyy-mm-dd", or null while they aren't configured.
    /// </summary>
    public static JsonObject MainConfig(string definition, MainConfigValues values)
    {
        var config = SignupFormJson.ParseConfig(definition);

        var noEdit = new JsonArray();
        foreach (var key in NoEdit)
        {
            noEdit.Add(key);
        }

        config["no_edit"] = noEdit;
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
            ["game_titles"] = Keyed(
                values.GameTitles.Select(title =>
                    (
                        title.Id.ToString(CultureInfo.InvariantCulture),
                        new JsonObject
                        {
                            ["en"] = title.English,
                            ["da"] = title.Danish,
                            ["id"] = title.Id,
                        }
                    )
                )
            ),
        };
        config["current_financial_support"] = values.FinancialSupportCount;
        config["current_junior_participants"] = values.JuniorParticipantCount;
        // PHP adds the two settings as numbers; a missing one counts as 0
        config["junior_closed"] =
            values.JuniorParticipantCount
            >= NumberOf(config["max_junior_tickets"]) + NumberOf(config["max_junior_reserve"]);
        config["current_bus_tickets"] = values.BusTicketCount;
        if (values.BankFee is { } bankFee)
        {
            config["bank_fee"] = bankFee;
        }

        return config;
    }

    /// <summary>
    /// The convention day a run belongs to (getActivities): the Danish date it starts on, or the day before when it
    /// starts before day_cutoff o'clock, so a run late at night is listed with the evening before. Infosys used the
    /// weekday's number; Fastasys uses the date.
    /// </summary>
    public static DateOnly ConventionDay(DateTime startUtc, int dayCutoff)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(startUtc, DateTimeKind.Utc), Copenhagen);
        var day = DateOnly.FromDateTime(local);
        return local.Hour < dayCutoff ? day.AddDays(-1) : day;
    }

    /// <summary>
    /// A whole number from a config value: a number, or a text of digits as Infosys's editor saved them. Anything else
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
