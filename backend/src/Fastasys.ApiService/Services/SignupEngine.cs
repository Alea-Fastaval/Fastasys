using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fastasys.ApiService.Data.Entities;

namespace Fastasys.ApiService.Services;

/// <summary>
/// The signup engine (Infosys SignupApiModel::applySignup): reads a signup from the public signup, checks it and works
/// out what it gives the participant (fields, tickets, food, wear, activity wishes, hero availability) and what it
/// costs, as a breakdown per page in Infosys's shape. It doesn't touch the database: the caller loads the
/// <see cref="Context"/>, and confirming (step 9d) applies the <see cref="Plan"/>.
///
/// Fixes of Infosys's bugs, agreed on 2026-11-24 (B-numbers in the signup analysis) and 2026-12-06:
/// - B2: values are checked on submit too (Infosys checked enum columns only on confirm).
/// - B3: age, Alea membership, the participant category and financial support are read from the whole signup before
///   anything else, so the order of the pages and keys doesn't matter.
/// - B5: a ticket's organizer and Alea ticks must match exactly; B6: a game master wish costs nothing; B7: a game master
///   wish on an activity without game masters is refused; B9: the GDPR consent must be given; B10: the nickname is cut
///   nowhere but may be at most 20 characters; B11: hero availability is sent by date; B16: wear costs the price for
///   the participant's own category, else the regular participant's price (Infosys's charged price).
/// - Tickets are found by their explicit fields (kind, partout, day, age group, ticks), never by name; the signup needs
///   exactly one type that fits.
/// - The parent ticket is a line in the entry part of the breakdown (Infosys's entry page overwrote it).
/// - A key is only read on the page that has it (as an item, or from the page's module), so a page that is closed
///   during the late signup can't be filled through another page.
/// </summary>
public static class SignupEngine
{
    // Infosys: misc:party1 (the sparkling wine) needs this age
    public const int WineAge = 18;

    // Infosys: a wear type without its own maximum may be ordered this many times per order
    public const int DefaultMaxWearOrder = 10;

    // Infosys: misc:extra_support / misc:secret_support buy the "Rig onkel - N00" type, N from 1 to 15
    public const int MaxSupportHundreds = 15;

    // B10 (agreed 2026-11-24): at most 20 characters (Infosys cut it at 17 bytes)
    public const int MaxNicknameLength = 20;

    // Column sizes of Infosys deltagere (tinyint)
    private const int MaxTinyUnsigned = 255;

    // The participant category each value of the "participant" radio gives. Infosys looked the category up by name;
    // Fastasys's categories are named Junior and Forældre.
    public static readonly IReadOnlyDictionary<string, int> CategoryByValue = new Dictionary<string, int>(
        StringComparer.Ordinal
    )
    {
        ["Deltager"] = ParticipantCategory.ParticipantId,
        ["Arrangør"] = ParticipantCategory.OrganizerId,
        ["Juniordeltager"] = ParticipantCategory.JuniorId,
        ["Forælder"] = ParticipantCategory.ParentId,
    };

    // Infosys deltagere.sprog values (activity_language:<value>)
    private static readonly IReadOnlyDictionary<string, ParticipantLanguage> Languages = new Dictionary<
        string,
        ParticipantLanguage
    >(StringComparer.Ordinal)
    {
        ["dansk"] = ParticipantLanguage.Danish,
        ["engelsk"] = ParticipantLanguage.English,
        ["skandinavisk"] = ParticipantLanguage.Scandinavian,
    };

    // Infosys deltagere.sleeping_area values (sleeping_area:<value>)
    private static readonly IReadOnlyDictionary<string, SleepingArea> SleepingAreas = new Dictionary<
        string,
        SleepingArea
    >(StringComparer.Ordinal)
    {
        ["regular"] = SleepingArea.Regular,
        ["sober"] = SleepingArea.Sober,
        ["youth"] = SleepingArea.Youth,
        ["organizer"] = SleepingArea.Organizer,
        ["family"] = SleepingArea.Family,
    };

    // The hero grid's time slots (hero:<date>-<slot>); Infosys stored them as the hours "7-12", "12-17", "17-24"
    private static readonly IReadOnlyDictionary<string, HeroPeriod> HeroPeriods = new Dictionary<string, HeroPeriod>(
        StringComparer.Ordinal
    )
    {
        ["morning"] = HeroPeriod.Morning,
        ["afternoon"] = HeroPeriod.Afternoon,
        ["evening"] = HeroPeriod.Evening,
    };

    // A ticket type the signup may pick (IsOfferedInSignup)
    public sealed record TicketOption(
        int Id,
        int Price,
        DateOnly Day,
        TicketKind Kind,
        bool IsAllConvention,
        TicketAgeGroup AgeGroup = TicketAgeGroup.All,
        bool IsForAleaMembers = false,
        bool IsForOrganizers = false,
        bool IsFastaFamily = false
    );

    // A food type on a serving (main's model: a day and meal period with the food types served)
    public sealed record FoodOption(int FoodTypeId, decimal Price, MealPeriod? MealPeriod);

    public sealed record ServingOption(int Id, DateOnly Date, IReadOnlyDictionary<int, FoodOption> FoodTypes);

    public sealed record WearPriceOption(int Id, int Price);

    // A wear type with its price per participant category and its variants
    public sealed record WearOption(
        int Id,
        int MaxOrder,
        IReadOnlyDictionary<int, WearPriceOption> PricesByCategory,
        IReadOnlyList<WearRules.VariantAttribute> Variants
    );

    // A schedule the signup offers (not cancelled, of an activity that isn't hidden or a system activity). IsFull: the
    // activity's MaxSignups is reached by other participants' wishes to play.
    public sealed record RunOption(int Id, int ActivityId, int? MinAge, int GameMastersPerTeam, int Price, bool IsFull);

    /// <summary>Everything the engine reads besides the signup itself</summary>
    public sealed record Context
    {
        public required IReadOnlyDictionary<string, SignupPageDefinition> Pages { get; init; }

        // The stored main module (age_kid, age_young, max_junior_tickets, main_signup_only)
        public required JsonObject MainConfig { get; init; }

        // The number of player priorities (activities' choices.prio in the signup's language)
        public required int ChoiceCount { get; init; }

        public bool IsLate { get; init; }
        public bool IsJuniorOpen { get; init; }
        public DateOnly? ConventionStart { get; init; }
        public DateOnly? ConventionEnd { get; init; }

        // The Danish date today, for the age when the convention start isn't set
        public DateOnly Today { get; init; }

        // Junior participants who aren't annulled (Infosys current_junior_participants)
        public int JuniorParticipantCount { get; init; }

        public IReadOnlyList<TicketOption> Tickets { get; init; } = [];
        public IReadOnlySet<int> CategoryIds { get; init; } = new HashSet<int>();
        public IReadOnlySet<string> CountryCodes { get; init; } = new HashSet<string>();
        public IReadOnlySet<int> OrganizerAreaIds { get; init; } = new HashSet<int>();

        // The scenarios and board games a participant can have written or designed (game_id)
        public IReadOnlySet<int> GameIds { get; init; } = new HashSet<int>();

        public IReadOnlyDictionary<int, ServingOption> Servings { get; init; } = new Dictionary<int, ServingOption>();
        public IReadOnlyDictionary<int, WearOption> Wear { get; init; } = new Dictionary<int, WearOption>();

        public IReadOnlyDictionary<int, WearRules.Attribute> WearAttributes { get; init; } =
            new Dictionary<int, WearRules.Attribute>();

        public IReadOnlyDictionary<int, RunOption> Runs { get; init; } = new Dictionary<int, RunOption>();
    }

    public sealed record PlannedFood(int FoodTypeId, DateOnly Date);

    public sealed record PlannedWearOrder(int WearPriceId, int Amount, IReadOnlyList<int> AttributeIds);

    public sealed record PlannedWish(int ScheduleId, RunSeatRole Role, int Priority);

    public sealed record PlannedHeroAvailability(DateOnly Date, HeroPeriod Period);

    /// <summary>
    /// What the signup gives the participant besides the fields set on the participant itself. Infosys replaced the
    /// tickets and hero availability on every signup, and the food, activity wishes and wear only when their page was
    /// sent (Replaces*).
    /// </summary>
    public sealed class Plan
    {
        public List<int> TicketTypeIds { get; } = [];
        public List<PlannedFood> Foods { get; } = [];
        public bool ReplacesFoods { get; set; }
        public List<PlannedWearOrder> WearOrders { get; } = [];
        public bool ReplacesWearOrders { get; set; }
        public List<PlannedWish> Wishes { get; } = [];
        public bool ReplacesWishes { get; set; }
        public List<PlannedHeroAvailability> HeroAvailability { get; } = [];

        // gdpr_accept was "on"
        public bool GdprAccepted { get; set; }

        // knows_fastaval_from: the option's number; null when it wasn't sent
        public int? KnowsFastavalFrom { get; set; }

        // Infosys original_price: the signup's total
        public decimal OriginalPrice { get; set; }
    }

    /// <summary>
    /// The result in Infosys's shape: errors and breakdown lines per page ({page: [...]}), and the total.
    /// </summary>
    public sealed class Outcome
    {
        public JsonObject Errors { get; } = new();
        public JsonObject Categories { get; } = new();
        public decimal Total { get; set; }
        public Plan Plan { get; } = new();

        public bool HasErrors => Errors.Count > 0;
    }

    /// <summary>
    /// Applies the signup ({page: {key: value}}) to the participant (a new one for a dry run) and returns the errors,
    /// the breakdown and the plan. The participant's fields are set as they are read, like Infosys's applySignup.
    /// </summary>
    public static Outcome Apply(JsonObject signup, Context context, Participant participant) =>
        new Application(signup, context, participant).Run();

    // An item of a page by its infosys_id (Infosys createLookup)
    private sealed record LookupEntry(SignupItemDefinition Item, bool Disabled, bool Required, bool NoSubmit);

    private sealed class Application(JsonObject signup, Context context, Participant participant)
    {
        private readonly Outcome outcome = new();

        private readonly IReadOnlySet<string> hiddenPages = SignupPublicContent.HiddenPages(
            context.MainConfig,
            context.IsLate,
            context.IsJuniorOpen
        );

        private readonly int ageKid = SignupPublicContent.NumberOf(context.MainConfig["age_kid"]);
        private readonly int ageYoung = SignupPublicContent.NumberOf(context.MainConfig["age_young"]);

        // Read from the whole signup first (B3)
        private int? age;
        private int? categoryId;
        private bool isAlea;
        private bool financialSupport;
        private string? financialSupportPage;
        private readonly Dictionary<(string Page, string Key), decimal> foodPrices = [];
        private int freeBreakfastsLeft;
        private int freeDinnersLeft;

        // Collected while reading
        private readonly List<ParticipantLanguage> languages = [];
        private readonly List<SleepingArea> sleepingAreas = [];
        private string juniorContact = string.Empty;
        private bool pronounsSent;
        private TicketOption? parentTicket;
        private bool parentLineAdded;

        private bool IsOrganizer => categoryId == ParticipantCategory.OrganizerId;

        public Outcome Run()
        {
            ReadAhead();

            // The parent ticket (Infosys: category 11), picked before the pages so the entry page has its line
            // whichever page has the participant radio
            if (categoryId == ParticipantCategory.ParentId)
            {
                parentTicket = PickTicket(
                    "entry",
                    "parent",
                    type => type.Kind == TicketKind.Parent,
                    ownGroup: null,
                    new JsonObject { ["info"] = "parent" }
                );
                if (parentTicket != null)
                {
                    outcome.Plan.TicketTypeIds.Add(parentTicket.Id);
                }
            }

            foreach (var (pageKey, pageNode) in signup)
            {
                ApplyPage(pageKey, pageNode);
            }

            // The parent ticket's line when the entry page wasn't read as a page
            if (parentTicket != null && !parentLineAdded)
            {
                AddFirstLine("entry", ParentLine(), parentTicket.Price);
            }

            Finish();
            outcome.Plan.OriginalPrice = outcome.Total;
            return outcome;
        }

        // --- Reading ahead (B3) ---

        private void ReadAhead()
        {
            DateOnly? birthDate = null;
            var foodOrders = new List<((string Page, string Key) Id, PriceRules.FoodOrder Order)>();

            foreach (var (pageKey, key, value) in ReadableItems())
            {
                var text = TextOf(value);
                switch (key)
                {
                    case "birthdate":
                        birthDate = TryDate(text, out var date) ? date : null;
                        break;
                    case "participant":
                        categoryId =
                            text != null
                            && CategoryByValue.TryGetValue(text, out var category)
                            && context.CategoryIds.Contains(category)
                                ? category
                                : null;
                        break;
                    case "misc:alea":
                        isAlea = text == "on";
                        break;
                    case "financial_struggle":
                        if (text == "on")
                        {
                            financialSupport = true;
                            financialSupportPage = pageKey;
                        }
                        break;
                    default:
                        if (key.StartsWith("food:", StringComparison.Ordinal) && FoodOf(key, text) is { } food)
                        {
                            foodOrders.Add(
                                (
                                    (pageKey, key),
                                    new PriceRules.FoodOrder(
                                        FoodOrders.OrderDate(food.Serving.Date),
                                        food.Type.FoodTypeId,
                                        food.Type.Price,
                                        food.Type.MealPeriod,
                                        1
                                    )
                                )
                            );
                        }
                        break;
                }
            }

            age = birthDate is { } birth
                ? ParticipantRules.AgeOn(birth, context.ConventionStart ?? context.Today)
                : null;

            var (prices, breakfastsLeft, dinnersLeft) = PriceRules.FoodPrices(
                foodOrders.Select(order => order.Order).ToList(),
                financialSupport
            );
            for (var i = 0; i < foodOrders.Count; i++)
            {
                foodPrices[foodOrders[i].Id] = prices[i];
            }
            freeBreakfastsLeft = breakfastsLeft;
            freeDinnersLeft = dinnersLeft;
        }

        // The items that will be read: of known, open pages, not disabled, on their own page
        private IEnumerable<(string Page, string Key, JsonNode? Value)> ReadableItems()
        {
            foreach (var (pageKey, pageNode) in signup)
            {
                if (
                    pageNode is not JsonObject items
                    || hiddenPages.Contains(pageKey)
                    || !context.Pages.TryGetValue(pageKey, out var page)
                )
                {
                    continue;
                }

                var lookup = Lookup(pageKey, page);
                foreach (var (key, value) in items)
                {
                    if ((lookup.TryGetValue(key, out var entry) && entry.Disabled) || !BelongsTo(page, lookup, key))
                    {
                        continue;
                    }
                    yield return (pageKey, key, value);
                }
            }
        }

        // --- Pages ---

        private void ApplyPage(string pageKey, JsonNode? pageNode)
        {
            // Infosys: a page closed during the late signup is skipped with a warning; here also the junior page before
            // the junior signup opens (the pages the page list leaves out)
            if (hiddenPages.Contains(pageKey))
            {
                outcome.Categories[pageKey] = new JsonArray
                {
                    new JsonObject { ["special_module"] = "submit", ["warning"] = "page_disabled" },
                };
                return;
            }

            if (pageNode is not JsonObject items || !context.Pages.TryGetValue(pageKey, out var page))
            {
                AddError(pageKey, new JsonObject { ["type"] = "missing_page", ["info"] = pageKey });
                return;
            }

            // Infosys removed the participant's food, activity wishes and wear when their page was sent
            switch (pageKey)
            {
                case "food":
                    outcome.Plan.ReplacesFoods = true;
                    break;
                case "activity":
                    outcome.Plan.ReplacesWishes = true;
                    break;
                case "wear":
                    outcome.Plan.ReplacesWearOrders = true;
                    break;
            }

            var lookup = Lookup(pageKey, page);

            // Infosys: a required, enabled item must be sent (isset: null counts as missing)
            foreach (var (key, entry) in lookup)
            {
                if (entry.Required && !entry.Disabled && !entry.NoSubmit && items[key] == null)
                {
                    AddError(
                        pageKey,
                        new JsonObject
                        {
                            ["type"] = "required",
                            ["info"] = $"{pageKey} {key}",
                            ["id"] = key,
                        }
                    );
                }
            }

            var entries = new JsonArray();
            var pageTotal = 0m;

            if (pageKey == "entry" && parentTicket != null)
            {
                entries.Add(ParentLine());
                pageTotal += parentTicket.Price;
                parentLineAdded = true;
            }

            foreach (var (key, value) in items)
            {
                // null isn't sent (isset), as for required items above
                if (value == null)
                {
                    continue;
                }

                if (lookup.TryGetValue(key, out var entry) && entry.Disabled)
                {
                    entries.Add(
                        new JsonObject
                        {
                            ["special_module"] = "submit",
                            ["warning"] = "input_disabled",
                            ["id"] = key,
                        }
                    );
                    continue;
                }

                if (!BelongsTo(page, lookup, key))
                {
                    AddError(pageKey, new JsonObject { ["type"] = "no_field", ["info"] = $"{pageKey} {key}" });
                    continue;
                }

                pageTotal += ApplyItem(pageKey, lookup, key, value, entries);
            }

            if (financialSupport && financialSupportPage == pageKey)
            {
                // Infosys: none of the free meals used is an error, and any left over a warning
                if (freeBreakfastsLeft == PriceRules.FreeBreakfasts && freeDinnersLeft == PriceRules.FreeDinners)
                {
                    AddError(
                        pageKey,
                        new JsonObject
                        {
                            ["type"] = "no_food_credits_used",
                            ["id"] = "financial_struggle",
                            ["module"] = "food",
                        }
                    );
                }
                if (freeBreakfastsLeft > 0 || freeDinnersLeft > 0)
                {
                    entries.Add(
                        new JsonObject
                        {
                            ["special_module"] = "food",
                            ["warning"] = "unused_food_credits",
                            ["key"] = "financial_struggle",
                            ["breakfast_remaining"] = freeBreakfastsLeft,
                            ["dinner_remaining"] = freeDinnersLeft,
                        }
                    );
                }
            }

            if (entries.Count > 0)
            {
                AddCategory(pageKey, entries, pageTotal);
            }
        }

        private void AddCategory(string pageKey, JsonArray entries, decimal total)
        {
            entries.Add(new JsonObject { ["key"] = "sub_total", ["value"] = total });
            outcome.Categories[pageKey] = entries;
            outcome.Total += total;
        }

        // Puts a line first in a page's breakdown, joining what the page already has (e.g. its page_disabled warning)
        private void AddFirstLine(string pageKey, JsonObject line, decimal price)
        {
            if (outcome.Categories[pageKey] is not JsonArray entries)
            {
                AddCategory(pageKey, [line], price);
                return;
            }

            entries.Insert(0, line);
            if (
                entries.OfType<JsonObject>().FirstOrDefault(entry => TextOf(entry["key"]) == "sub_total") is
                { } subTotal
            )
            {
                subTotal["value"] = subTotal["value"]!.GetValue<decimal>() + price;
            }
            else
            {
                entries.Add(new JsonObject { ["key"] = "sub_total", ["value"] = price });
            }
            outcome.Total += price;
        }

        // Reads one key and returns its price. Lines go into entries; a key with an error gets no line.
        private decimal ApplyItem(
            string pageKey,
            IReadOnlyDictionary<string, LookupEntry> lookup,
            string key,
            JsonNode? value,
            JsonArray entries
        )
        {
            switch (key)
            {
                case "wear_orders":
                    return ApplyWearOrders(pageKey, value, entries);
                case "pronouns":
                    ApplyPronouns(pageKey, key, value, entries);
                    return 0;
            }

            var text = TextOf(value);
            if (text == null)
            {
                AddError(pageKey, WrongValue(key));
                return 0;
            }

            var colon = key.IndexOf(':');
            if (colon < 0)
            {
                ApplyField(pageKey, lookup, key, text, entries);
                return 0;
            }

            // Infosys: an unticked checkbox ("off") is skipped
            if (text == "off")
            {
                return 0;
            }

            var group = key[..colon];
            var item = key[(colon + 1)..];
            var line = new JsonObject { ["key"] = key, ["value"] = text };
            decimal price;
            switch (group)
            {
                case "junior":
                    if (!ApplyJunior(pageKey, key, item, text, out price))
                        return 0;
                    break;
                case "entry":
                    if (!IsOn(pageKey, key, text) || !ApplyEntry(pageKey, key, item, text, out price))
                        return 0;
                    break;
                case "sleeping":
                    if (!IsOn(pageKey, key, text) || !ApplySleeping(pageKey, key, item, text, out price))
                        return 0;
                    break;
                case "sleeping_area":
                    if (!IsOn(pageKey, key, text))
                        return 0;
                    if (!SleepingAreas.TryGetValue(item, out var area))
                    {
                        AddError(pageKey, new JsonObject { ["type"] = "unknown_sleeping_area", ["id"] = key });
                        return 0;
                    }
                    if (!sleepingAreas.Contains(area))
                        sleepingAreas.Add(area);
                    price = 0;
                    break;
                case "misc":
                    if (!ApplyMisc(pageKey, key, item, text, line, out price))
                        return 0;
                    break;
                case "food":
                    if (!ApplyFood(pageKey, key, text, out price))
                        return 0;
                    break;
                case "hero":
                    if (!IsOn(pageKey, key, text) || !ApplyHero(pageKey, key, item))
                        return 0;
                    price = 0;
                    break;
                case "activity":
                    if (!ApplyActivity(pageKey, key, item, text, line, out price))
                        return 0;
                    break;
                case "activity_language":
                    if (!IsOn(pageKey, key, text))
                        return 0;
                    if (!Languages.TryGetValue(item, out var language))
                    {
                        AddError(pageKey, new JsonObject { ["type"] = "unknown_language", ["id"] = key });
                        return 0;
                    }
                    if (!languages.Contains(language))
                        languages.Add(language);
                    price = 0;
                    break;
                case "note":
                    if (!ApplyNote(pageKey, key, item, text))
                        return 0;
                    // Infosys: an empty note isn't shown in the breakdown
                    if (text.Length == 0)
                        return 0;
                    price = 0;
                    break;
                default:
                    AddError(pageKey, NoField(key));
                    return 0;
            }

            line["price"] = price;
            entries.Add(line);
            return price;
        }

        // --- Keys without a colon: participant fields ---

        private void ApplyField(
            string pageKey,
            IReadOnlyDictionary<string, LookupEntry> lookup,
            string key,
            string text,
            JsonArray entries
        )
        {
            var ok = key switch
            {
                "participant" => ApplyCategory(pageKey, key, text),
                "fornavn" => SetText(pageKey, key, text, 128, v => participant.FirstName = v),
                "efternavn" => SetText(pageKey, key, text, 256, v => participant.LastName = v),
                "adresse1" => SetText(pageKey, key, text, 128, v => participant.AddressLine1 = v),
                "adresse2" => SetText(pageKey, key, text, 128, v => participant.AddressLine2 = v),
                "postnummer" => SetText(pageKey, key, text, 32, v => participant.ZipCode = v),
                "by" => SetText(pageKey, key, text, 128, v => participant.City = v),
                "ungdomsskole" => SetText(pageKey, key, text, 128, v => participant.YouthClub = v),
                // Infosys normalized both on every save (Deltagere::normalizePhone / normalizeEmail)
                "mobiltlf" => SetText(pageKey, key, ParticipantRules.NormalizePhone(text), 32, v =>
                    participant.PhoneNumber = v
                ),
                "email" => SetText(pageKey, key, ParticipantRules.NormalizeEmail(text), 512, v =>
                    participant.Email = v
                ),
                "nickname" => SetNickname(pageKey, key, text),
                "country" => SetCountry(pageKey, key, text),
                "birthdate" => SetBirthDate(pageKey, key, text),
                "main_lang" => SetMainLanguage(pageKey, key, text),
                "medbringer_mobil" => SetBool(pageKey, key, text, v => participant.SmsSignup = v),
                "photo_consent" => SetBool(pageKey, key, text, v => participant.PhotoConsent = v),
                "junior_gm" => SetBool(pageKey, key, text, v => participant.JuniorGameMaster = v),
                "supergds" => SetBool(pageKey, key, text, v => participant.SuperHero = v),
                "supergm" => SetBool(pageKey, key, text, v => participant.SuperGameMaster = v),
                "super_rules_guide" => SetBool(pageKey, key, text, v => participant.SuperRulesGuide = v),
                "ready_mandag" => SetBool(pageKey, key, text, v => participant.SetupHelpMonday = v),
                "ready_tirsdag" => SetBool(pageKey, key, text, v => participant.SetupHelpTuesday = v),
                "financial_struggle" => SetBool(pageKey, key, text, v => participant.FinancialSupport = v),
                "gdpr_accept" => SetBool(pageKey, key, text, v => outcome.Plan.GdprAccepted = v),
                "desired_activities" => SetInt(pageKey, key, text, v => participant.DesiredActivities = v ?? 0, false),
                "desired_diy_shifts" => SetInt(pageKey, key, text, v => participant.DesiredHeroTasks = v ?? 0, false),
                "gm_max" => SetInt(pageKey, key, text, v => participant.MaxGameMasterRuns = v, true),
                "rules_guide_max" => SetInt(pageKey, key, text, v => participant.MaxRulesGuideGames = v, true),
                "work_area" => SetOptionalId(pageKey, key, text, context.OrganizerAreaIds, v =>
                    participant.OrganizerAreaId = v
                ),
                "game_id" => SetOptionalId(pageKey, key, text, context.GameIds, v => participant.GameActivityId = v),
                "knows_fastaval_from" => SetKnowsFastavalFrom(pageKey, lookup, key, text),
                _ => UnknownField(pageKey, key),
            };

            // Infosys: empty, 0 and unticked fields aren't shown in the breakdown
            if (ok && !(text.Length == 0 || IsLooseZero(text) || text == "off"))
            {
                entries.Add(
                    new JsonObject
                    {
                        ["key"] = key,
                        ["value"] = text,
                        ["price"] = 0,
                    }
                );
            }
        }

        private bool UnknownField(string pageKey, string key)
        {
            AddError(pageKey, new JsonObject { ["type"] = "no_field", ["info"] = $"participant {key}" });
            return false;
        }

        // The participant category (the parent ticket is picked in Run)
        private bool ApplyCategory(string pageKey, string key, string text)
        {
            if (!CategoryByValue.TryGetValue(text, out var category) || !context.CategoryIds.Contains(category))
            {
                AddError(pageKey, WrongEnum(key, text));
                return false;
            }

            participant.CategoryId = category;
            return true;
        }

        private JsonObject ParentLine() =>
            new()
            {
                ["key"] = "parent",
                ["value"] = "on",
                ["price"] = parentTicket!.Price,
            };

        private bool SetText(string pageKey, string key, string text, int max, Action<string> set)
        {
            if (text.Length > max)
            {
                AddError(pageKey, TooLong(key, max));
                return false;
            }
            set(text);
            return true;
        }

        private bool SetNickname(string pageKey, string key, string text)
        {
            if (new StringInfo(text).LengthInTextElements > MaxNicknameLength)
            {
                AddError(pageKey, TooLong(key, MaxNicknameLength));
                return false;
            }
            participant.Nickname = text;
            return true;
        }

        private bool SetCountry(string pageKey, string key, string text)
        {
            if (!context.CountryCodes.Contains(text))
            {
                AddError(pageKey, WrongEnum(key, text));
                return false;
            }
            participant.CountryCode = text;
            return true;
        }

        // An empty birth date means unknown
        private bool SetBirthDate(string pageKey, string key, string text)
        {
            if (text.Length == 0)
            {
                participant.BirthDate = null;
                return true;
            }
            if (!TryDate(text, out var date))
            {
                AddError(pageKey, WrongValue(key));
                return false;
            }
            participant.BirthDate = date;
            return true;
        }

        private bool SetMainLanguage(string pageKey, string key, string text)
        {
            PreferredLanguage? language = text switch
            {
                "da" => PreferredLanguage.Danish,
                "en" => PreferredLanguage.English,
                _ => null,
            };
            if (language == null)
            {
                AddError(pageKey, WrongEnum(key, text));
                return false;
            }
            participant.PreferredLanguage = language.Value;
            return true;
        }

        // A checkbox: "on" or "off" (B2; Infosys's enum check on confirm turned them into ja/nej)
        private bool SetBool(string pageKey, string key, string text, Action<bool> set)
        {
            if (text is not ("on" or "off"))
            {
                AddError(pageKey, WrongEnum(key, text));
                return false;
            }
            set(text == "on");
            return true;
        }

        // A whole number from 0 to 255 (Infosys tinyint). Empty is 0 (Infosys's rule for int columns), or none where
        // Fastasys has no value.
        private bool SetInt(string pageKey, string key, string text, Action<int?> set, bool emptyIsNone)
        {
            if (text.Length == 0)
            {
                set(emptyIsNone ? null : 0);
                return true;
            }
            if (
                !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                || number > MaxTinyUnsigned
            )
            {
                AddError(pageKey, WrongValue(key));
                return false;
            }
            set(number);
            return true;
        }

        // An organizer area or game: empty is none, else a known id
        private bool SetOptionalId(string pageKey, string key, string text, IReadOnlySet<int> known, Action<int?> set)
        {
            if (text.Length == 0)
            {
                set(null);
                return true;
            }
            if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || !known.Contains(id))
            {
                AddError(pageKey, WrongEnum(key, text));
                return false;
            }
            set(id);
            return true;
        }

        // "How did you hear about Fastaval": one of the item's option numbers, empty is 0 (Infosys's default)
        private bool SetKnowsFastavalFrom(
            string pageKey,
            IReadOnlyDictionary<string, LookupEntry> lookup,
            string key,
            string text
        )
        {
            var options = lookup.TryGetValue(key, out var entry) ? entry.Item.Options : null;
            var isOption = options == null || options.Count == 0 || options.Any(option => option.Value == text);
            if (text.Length == 0 && isOption)
            {
                outcome.Plan.KnowsFastavalFrom = 0;
                return true;
            }
            if (
                !isOption
                || !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                || number > MaxTinyUnsigned
            )
            {
                AddError(pageKey, WrongEnum(key, text));
                return false;
            }
            outcome.Plan.KnowsFastavalFrom = number;
            return true;
        }

        // Infosys's pronoun module: "ask", or one or two codes. "none" (Infosys's default) is refused: pronouns are
        // required (agreed 2026-11-21).
        private void ApplyPronouns(string pageKey, string key, JsonNode? value, JsonArray entries)
        {
            pronounsSent = true;
            var text = TextOf(value);
            if (text == null || !ParticipantRules.IsValidPronouns(text))
            {
                AddError(
                    pageKey,
                    new JsonObject
                    {
                        ["type"] = "pronouns_fail",
                        ["info"] = "pronouns",
                        ["value"] = text,
                        ["module"] = "pronouns",
                    }
                );
                return;
            }

            participant.Pronouns = text;
            entries.Add(
                new JsonObject
                {
                    ["special_module"] = "pronouns",
                    ["key"] = key,
                    ["value"] = text,
                }
            );
        }

        // --- Tickets ---

        // The participant's age group for tickets: Child under age_kid, Young under age_young, else Adult
        private TicketAgeGroup? OwnAgeGroup =>
            age is int years
                ? years < ageKid
                    ? TicketAgeGroup.Child
                    : years < ageYoung
                        ? TicketAgeGroup.Young
                        : TicketAgeGroup.Adult
                : null;

        // The one ticket type that fits. With an age group, a type for the participant's own group wins over one for all
        // ages (agreed 2026-12-06). None or several is an error that tells the staff which type is missing.
        private TicketOption? PickTicket(
            string pageKey,
            string info,
            Func<TicketOption, bool> fits,
            TicketAgeGroup? ownGroup,
            JsonObject details
        )
        {
            var candidates = context.Tickets.Where(fits).ToList();
            if (ownGroup is { } group)
            {
                var own = candidates.Where(type => type.AgeGroup == group).ToList();
                candidates =
                    own.Count > 0 ? own : candidates.Where(type => type.AgeGroup == TicketAgeGroup.All).ToList();
            }
            if (candidates.Count == 1)
            {
                return candidates[0];
            }

            details["type"] = candidates.Count == 0 ? "no_entry" : "several_entries";
            details["info"] = info;
            AddError(pageKey, details);
            return null;
        }

        private bool AddTicket(TicketOption? ticket, out decimal price)
        {
            price = ticket?.Price ?? 0;
            if (ticket == null)
            {
                return false;
            }
            outcome.Plan.TicketTypeIds.Add(ticket.Id);
            return true;
        }

        private bool NeedsAge(string pageKey, string key)
        {
            if (age != null)
            {
                return true;
            }
            AddError(pageKey, new JsonObject { ["type"] = "no_age", ["id"] = key });
            return false;
        }

        // entry:partout or entry:<day number> (day 1 is the convention's first day)
        private bool ApplyEntry(string pageKey, string key, string item, string text, out decimal price)
        {
            price = 0;
            if (!NeedsAge(pageKey, key))
            {
                return false;
            }

            var adultEnough = age >= ageKid;
            var details = new JsonObject
            {
                ["age"] = age,
                ["alea"] = isAlea,
                ["organizer"] = IsOrganizer,
            };
            if (item == "partout")
            {
                // The Alea and organizer partout entrances are for 15 and over (organizers: agreed 2026-12-06); both
                // ticks must match (B5)
                return AddTicket(
                    PickTicket(
                        pageKey,
                        $"{key} {text}",
                        type =>
                            type.Kind == TicketKind.Entrance
                            && type.IsAllConvention
                            && !type.IsFastaFamily
                            && type.IsForAleaMembers == (adultEnough && isAlea)
                            && type.IsForOrganizers == (adultEnough && IsOrganizer),
                        OwnAgeGroup,
                        details
                    ),
                    out price
                );
            }

            // A day ticket is never an Alea or organizer type (Infosys: Indgang - Enkelt or GRATIST Dagsbillet)
            var day = ConventionDay(item);
            return AddTicket(
                PickTicket(
                    pageKey,
                    $"{key} {text}",
                    type =>
                        day != null
                        && type.Kind == TicketKind.Entrance
                        && !type.IsAllConvention
                        && type.Day == day
                        && !type.IsForAleaMembers
                        && !type.IsForOrganizers
                        && !type.IsFastaFamily,
                    OwnAgeGroup,
                    details
                ),
                out price
            );
        }

        // sleeping:partout or sleeping:<day number>. Alea membership plays no part (agreed 2026-12-06).
        private bool ApplySleeping(string pageKey, string key, string item, string text, out decimal price)
        {
            price = 0;
            if (!NeedsAge(pageKey, key))
            {
                return false;
            }

            var details = new JsonObject { ["organizer"] = IsOrganizer };
            if (item == "partout")
            {
                // Infosys reads FastaFamily from the same page
                var family = TextOf(signup[pageKey]?["sleeping_area:family"]) == "on";
                var organizer = !family && age >= ageKid && IsOrganizer;
                return AddTicket(
                    PickTicket(
                        pageKey,
                        $"{key} {text}",
                        type =>
                            type.Kind == TicketKind.Sleeping
                            && type.IsAllConvention
                            && type.IsFastaFamily == family
                            && !type.IsForAleaMembers
                            && type.IsForOrganizers == organizer,
                        OwnAgeGroup,
                        details
                    ),
                    out price
                );
            }

            var day = ConventionDay(item);
            return AddTicket(
                PickTicket(
                    pageKey,
                    $"{key} {text}",
                    type =>
                        day != null
                        && type.Kind == TicketKind.Sleeping
                        && !type.IsAllConvention
                        && type.Day == day
                        && !type.IsFastaFamily
                        && !type.IsForAleaMembers
                        && !type.IsForOrganizers,
                    OwnAgeGroup,
                    details
                ),
                out price
            );
        }

        // Day number N (1 = the first day) as a date: Infosys added N - 1 days to con.start
        private DateOnly? ConventionDay(string item) =>
            context.ConventionStart is { } start
            && int.TryParse(item, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            && number >= 1
                ? start.AddDays(number - 1)
                : null;

        // junior:entrance, junior:plus and the contact person
        private bool ApplyJunior(string pageKey, string key, string item, string text, out decimal price)
        {
            price = 0;
            switch (item)
            {
                case "entrance":
                    if (!IsOn(pageKey, key, text))
                        return false;
                    // Infosys: the reserve ticket once the junior tickets are gone
                    var maxJunior = SignupPublicContent.NumberOf(context.MainConfig["max_junior_tickets"]);
                    var kind =
                        context.JuniorParticipantCount >= maxJunior ? TicketKind.JuniorReserve : TicketKind.Junior;
                    return AddTicket(
                        PickTicket(
                            pageKey,
                            $"{key} {text}",
                            type => type.Kind == kind,
                            ownGroup: null,
                            new JsonObject()
                        ),
                        out price
                    );

                // Infosys read it into a variable it never used; only the client uses it
                case "plus":
                    return IsOn(pageKey, key, text);

                case "contact_name":
                    juniorContact += $"Navn: {text}\n";
                    return true;
                case "contact_number":
                    juniorContact += $"Telefon: {text}\n";
                    return true;
                case "contact_mail":
                    juniorContact += $"Email: {text}\n";
                    return true;

                default:
                    AddError(pageKey, NoField(key));
                    return false;
            }
        }

        private bool ApplyMisc(string pageKey, string key, string item, string text, JsonObject line, out decimal price)
        {
            price = 0;
            switch (item)
            {
                case "mattres":
                    return IsOn(pageKey, key, text)
                        && AddTicket(SimpleTicket(pageKey, key, text, TicketKind.Mattress), out price);

                case "party1":
                    if (!IsOn(pageKey, key, text) || !NeedsAge(pageKey, key))
                        return false;
                    if (age < WineAge)
                    {
                        AddError(
                            pageKey,
                            new JsonObject
                            {
                                ["type"] = "wine_too_young",
                                ["id"] = key,
                                ["age"] = age,
                            }
                        );
                        return false;
                    }
                    return AddTicket(SimpleTicket(pageKey, key, text, TicketKind.Party), out price);

                case "alea":
                    return IsOn(pageKey, key, text)
                        && AddTicket(SimpleTicket(pageKey, key, text, TicketKind.AleaMembership), out price);

                // Infosys: no ticket fee for children
                case "ticket_fee":
                    if (!IsOn(pageKey, key, text) || !NeedsAge(pageKey, key))
                        return false;
                    if (age < ageKid)
                        return false;
                    return AddTicket(SimpleTicket(pageKey, key, text, TicketKind.TicketFee), out price);

                case "fastaval_bus":
                    return IsOn(pageKey, key, text)
                        && AddTicket(SimpleTicket(pageKey, key, text, TicketKind.Bus), out price);

                case "extra_support":
                    return ApplySupport(pageKey, key, text, TicketKind.RichUncle, line, out price);
                case "secret_support":
                    return ApplySupport(pageKey, key, text, TicketKind.SecretUncle, line, out price);

                default:
                    AddError(pageKey, NoField(key));
                    return false;
            }
        }

        private TicketOption? SimpleTicket(string pageKey, string key, string text, TicketKind kind) =>
            PickTicket(pageKey, $"{key} {text}", type => type.Kind == kind, ownGroup: null, new JsonObject());

        // Rich or secret uncle: the amount in whole hundreds, at most 1500, buys the type of that kind with that price.
        // Below 100 nothing is bought and nothing shown (Infosys).
        private bool ApplySupport(
            string pageKey,
            string key,
            string text,
            TicketKind kind,
            JsonObject line,
            out decimal price
        )
        {
            price = 0;
            var hundreds = Math.Min(MaxSupportHundreds, PhpIntval(text) / 100);
            if (hundreds == 0)
            {
                return false;
            }

            line["value"] = "on";
            return AddTicket(
                PickTicket(
                    pageKey,
                    $"{key} {text}",
                    type => type.Kind == kind && type.Price == hundreds * 100,
                    ownGroup: null,
                    new JsonObject()
                ),
                out price
            );
        }

        // --- Food, hero, activities, notes ---

        // food:<serving id> = <food type id> (main's model: one food type per day and meal period, agreed 2026-12-06)
        private (ServingOption Serving, FoodOption Type)? FoodOf(string key, string? text) =>
            int.TryParse(key["food:".Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var servingId)
            && context.Servings.TryGetValue(servingId, out var serving)
            && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var typeId)
            && serving.FoodTypes.TryGetValue(typeId, out var type)
                ? (serving, type)
                : null;

        private bool ApplyFood(string pageKey, string key, string text, out decimal price)
        {
            price = 0;
            if (FoodOf(key, text) is not { } food)
            {
                AddError(pageKey, new JsonObject { ["type"] = "no_food", ["info"] = $"{key} {text}" });
                return false;
            }

            outcome.Plan.Foods.Add(new PlannedFood(food.Type.FoodTypeId, food.Serving.Date));
            price = foodPrices.GetValueOrDefault((pageKey, key));
            return true;
        }

        // hero:<yyyy-mm-dd>-<morning|afternoon|evening>: the participant can help the hero force then, in any category.
        // Infosys sent a weekday number and counted from con.start as if it were a Wednesday (B11).
        private bool ApplyHero(string pageKey, string key, string item)
        {
            var dash = item.LastIndexOf('-');
            if (dash < 0 || !HeroPeriods.TryGetValue(item[(dash + 1)..], out var period))
            {
                AddError(pageKey, new JsonObject { ["type"] = "unknown_time", ["info"] = key });
                return false;
            }
            if (!TryDate(item[..dash], out var date) || date < context.ConventionStart || date > context.ConventionEnd)
            {
                AddError(pageKey, new JsonObject { ["type"] = "unknown_day", ["info"] = key });
                return false;
            }

            outcome.Plan.HeroAvailability.Add(new PlannedHeroAvailability(date, period));
            return true;
        }

        // activity:<schedule id> = 1..N for a wish to play with that priority, N+1 to be game master, N+2 to be game
        // master and play with priority 1 (N = the number of priorities)
        private bool ApplyActivity(
            string pageKey,
            string key,
            string item,
            string text,
            JsonObject line,
            out decimal price
        )
        {
            price = 0;
            var choiceCount = context.ChoiceCount;
            if (
                !int.TryParse(item, NumberStyles.None, CultureInfo.InvariantCulture, out var scheduleId)
                || !context.Runs.TryGetValue(scheduleId, out var run)
            )
            {
                AddError(pageKey, new JsonObject { ["type"] = "no_run", ["info"] = $"{key} {text}" });
                return false;
            }
            if (
                !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var choice)
                || choice < 1
                || choice > choiceCount + 2
            )
            {
                AddError(pageKey, WrongValue(key));
                return false;
            }

            if (run.MinAge is { } minAge)
            {
                if (!NeedsAge(pageKey, key))
                    return false;
                if (age < minAge)
                {
                    AddError(
                        pageKey,
                        new JsonObject
                        {
                            ["type"] = "age_min",
                            ["age"] = age,
                            ["min_age"] = minAge,
                            ["activity"] = run.ActivityId,
                            ["module"] = "activities",
                        }
                    );
                    return false;
                }
            }

            // A full run only takes game masters
            if (run.IsFull && choice != choiceCount + 1)
            {
                AddError(
                    pageKey,
                    new JsonObject
                    {
                        ["type"] = "full_run",
                        ["activity"] = run.ActivityId,
                        ["module"] = "activities",
                    }
                );
                return false;
            }

            var plays = choice <= choiceCount || choice == choiceCount + 2;
            var runsIt = choice > choiceCount;
            if (runsIt && !SignupRules.CanWish(RunSeatRole.GameMaster, run.GameMastersPerTeam))
            {
                AddError(
                    pageKey,
                    new JsonObject
                    {
                        ["type"] = "no_game_masters",
                        ["activity"] = run.ActivityId,
                        ["module"] = "activities",
                    }
                );
                return false;
            }

            if (runsIt)
                outcome.Plan.Wishes.Add(new PlannedWish(run.Id, RunSeatRole.GameMaster, 0));
            if (plays)
                outcome.Plan.Wishes.Add(new PlannedWish(run.Id, RunSeatRole.Player, runsIt ? 1 : choice));

            line["value"] = choice;
            // B6: only a wish to play costs the activity's price
            price = plays ? run.Price : 0;
            return true;
        }

        // note:<name>: Infosys kept the notes as keys of a JSON column; Fastasys has a column for each of them
        private bool ApplyNote(string pageKey, string key, string item, string text)
        {
            switch (item)
            {
                case "comment":
                    participant.CommentNote = text;
                    return true;
                case "gds":
                    participant.HeroForceNote = text;
                    return true;
                case "junior_comment":
                    participant.JuniorComment = text;
                    return true;
                case "sleeping":
                    participant.SleepingNote = text;
                    return true;
                default:
                    AddError(pageKey, NoField(key));
                    return false;
            }
        }

        // --- Wear ---

        // wear_orders: [{wear_id, amount, attributes: {kind: attribute id}}]
        private decimal ApplyWearOrders(string pageKey, JsonNode? value, JsonArray entries)
        {
            if (value is not JsonArray orders)
            {
                AddError(pageKey, WrongValue("wear_orders"));
                return 0;
            }

            // The category from this signup, or the participant's own when it edits without changing it
            var category = categoryId ?? (participant.Id != 0 ? participant.CategoryId : null);
            if (category == null)
            {
                AddError(pageKey, new JsonObject { ["type"] = "no_user_category", ["info"] = "wear_orders" });
                return 0;
            }

            var total = 0m;
            foreach (var orderNode in orders)
            {
                total += ApplyWearOrder(pageKey, orderNode, category.Value, entries);
            }
            return total;
        }

        private decimal ApplyWearOrder(string pageKey, JsonNode? orderNode, int category, JsonArray entries)
        {
            var wearId = orderNode is JsonObject o ? IntOf(o["wear_id"]) : null;
            if (
                orderNode is not JsonObject order
                || wearId == null
                || !context.Wear.TryGetValue(wearId.Value, out var wear)
            )
            {
                AddError(
                    pageKey,
                    new JsonObject
                    {
                        ["type"] = "no_wear",
                        ["module"] = "wear",
                        ["info"] = "wear_order",
                    }
                );
                return 0;
            }

            // B16: the price for the participant's category, else the regular participant's
            if (
                !wear.PricesByCategory.TryGetValue(category, out var price)
                && !wear.PricesByCategory.TryGetValue(ParticipantCategory.ParticipantId, out price)
            )
            {
                AddError(
                    pageKey,
                    new JsonObject
                    {
                        ["type"] = "no_wear_price",
                        ["module"] = "wear",
                        ["info"] = "wear_order",
                        ["user_category_id"] = category,
                        ["wear_id"] = wear.Id,
                    }
                );
                return 0;
            }

            var amount = IntOf(order["amount"]);
            var max = wear.MaxOrder > 0 ? wear.MaxOrder : DefaultMaxWearOrder;
            if (amount == null || amount < 1 || amount > max)
            {
                AddError(
                    pageKey,
                    new JsonObject
                    {
                        ["type"] = "wear_order_range",
                        ["amount"] = order["amount"]?.DeepClone(),
                        ["max_order"] = max,
                        ["wear_id"] = wear.Id,
                        ["attributes"] = order["attributes"]?.DeepClone(),
                        ["module"] = "wear",
                    }
                );
                return 0;
            }

            // The attributes must be one choice of one of the wear type's variants (checked since 2026-11-26)
            var attributeIds = AttributeIdsOf(order["attributes"]);
            var chosen = attributeIds?.Select(id => context.WearAttributes.GetValueOrDefault(id)).ToList();
            if (
                chosen == null
                || chosen.Any(attribute => attribute == null)
                || !WearRules.MatchesVariant(chosen!, wear.Variants)
            )
            {
                AddError(
                    pageKey,
                    new JsonObject
                    {
                        ["type"] = "wear_order_fail",
                        ["info"] = "wear_order",
                        ["user_category_id"] = category,
                        ["wear_id"] = wear.Id,
                        ["amount"] = amount,
                        ["attributes"] = order["attributes"]?.DeepClone(),
                        ["module"] = "wear",
                    }
                );
                return 0;
            }

            outcome.Plan.WearOrders.Add(new PlannedWearOrder(price.Id, amount.Value, attributeIds!));
            var orderPrice = (decimal)price.Price * amount.Value;
            entries.Add(
                new JsonObject
                {
                    ["special_module"] = "wear",
                    ["key"] = "wear_orders",
                    ["value"] = order.DeepClone(),
                    ["wear_id"] = wear.Id,
                    ["price"] = orderPrice,
                    ["amount"] = amount,
                    ["attributes"] = order["attributes"]?.DeepClone() ?? new JsonArray(),
                    ["single_price"] = price.Price,
                }
            );
            return orderPrice;
        }

        // The attribute ids of {kind: id} (the plugin's shape) or [id, ...]; none is an empty list
        private static List<int>? AttributeIdsOf(JsonNode? node)
        {
            IEnumerable<JsonNode?>? values = node switch
            {
                null => [],
                JsonObject byKind => byKind.Select(entry => entry.Value),
                JsonArray list => list,
                _ => null,
            };
            if (values == null)
            {
                return null;
            }

            var ids = new List<int>();
            foreach (var value in values)
            {
                if (IntOf(value) is not { } id)
                {
                    return null;
                }
                ids.Add(id);
            }
            return ids;
        }

        // --- After all pages ---

        private void Finish()
        {
            participant.ActivityLanguages = [.. languages.Order()];
            participant.SleepingAreas = [.. sleepingAreas];

            // Infosys: an organizer must pick an organizer area. Scenario writers and board game designers are authors;
            // anyone else has no game.
            if (IsOrganizer && participant.OrganizerAreaId == null)
            {
                AddError("organizer", new JsonObject { ["type"] = "no_organizer_selection", ["id"] = "participant" });
            }
            else if (participant.OrganizerAreaId is OrganizerArea.ScenarioAuthorId or OrganizerArea.BoardGameDesignerId)
            {
                participant.IsAuthorOrDesigner = true;
            }
            else
            {
                participant.IsAuthorOrDesigner = false;
                participant.GameActivityId = null;
            }

            if (juniorContact.Length > 0)
            {
                participant.JuniorContact = juniorContact;
            }

            // B9: the GDPR consent must be given wherever the form asks for it (Infosys only checked that it was sent)
            if (!outcome.Plan.GdprAccepted && PageWithItem("gdpr_accept") is { } gdprPage)
            {
                AddError(gdprPage, new JsonObject { ["type"] = "required", ["id"] = "gdpr_accept" });
            }

            // Pronouns are required (agreed 2026-11-21), also when the page with them wasn't sent. Sent but not valid is
            // pronouns_fail only.
            if (!pronounsSent)
            {
                AddError(
                    PageWithModule("pronouns") ?? "practical",
                    new JsonObject { ["type"] = "required", ["id"] = "pronouns" }
                );
            }
        }

        private string? PageWithItem(string infosysId) =>
            context
                .Pages.Where(page =>
                    !hiddenPages.Contains(page.Key)
                    && Lookup(page.Key, page.Value).TryGetValue(infosysId, out var entry)
                    && !entry.Disabled
                )
                .Select(page => page.Key)
                .Order(StringComparer.Ordinal)
                .FirstOrDefault();

        private string? PageWithModule(string module) =>
            context
                .Pages.Where(page => page.Value.Sections?.Any(section => section.Module == module) == true)
                .Select(page => page.Key)
                .Order(StringComparer.Ordinal)
                .FirstOrDefault();

        // --- Helpers ---

        private Dictionary<string, LookupEntry> Lookup(string pageKey, SignupPageDefinition page)
        {
            // During the late signup, main's main_signup_only.items[page] are disabled (Infosys getPage's
            // disabled_items)
            var disabledItems = new HashSet<string>(StringComparer.Ordinal);
            if (context.IsLate && context.MainConfig["main_signup_only"]?["items"]?[pageKey] is JsonArray late)
            {
                foreach (var node in late)
                {
                    if (TextOf(node) is { } id)
                        disabledItems.Add(id);
                }
            }

            var lookup = new Dictionary<string, LookupEntry>(StringComparer.Ordinal);
            foreach (var section in page.Sections ?? [])
            {
                var sectionDisabled = IsTrue(section.Advanced, "disabled");
                foreach (var item in section.Items ?? [])
                {
                    if (item.InfosysId is not { } id)
                        continue;
                    lookup[id] = new LookupEntry(
                        item,
                        item.Disabled || sectionDisabled || disabledItems.Contains(id),
                        item.Required,
                        IsTrue(item.Advanced, "no_submit")
                    );
                }
            }
            return lookup;
        }

        // A key is read on its own page: an item of the page, or a key the page's module sends
        private static bool BelongsTo(
            SignupPageDefinition page,
            IReadOnlyDictionary<string, LookupEntry> lookup,
            string key
        ) =>
            lookup.ContainsKey(key)
            || page.Sections?.Any(section =>
                section.Module switch
                {
                    "activities" => key.StartsWith("activity:", StringComparison.Ordinal),
                    "food" => key.StartsWith("food:", StringComparison.Ordinal),
                    "hero" => key.StartsWith("hero:", StringComparison.Ordinal),
                    "pronouns" => key == "pronouns",
                    "wear" => key == "wear_orders",
                    _ => false,
                }
            ) == true;

        // A ticked checkbox sends "on" (B2)
        private bool IsOn(string pageKey, string key, string text)
        {
            if (text == "on")
            {
                return true;
            }
            AddError(pageKey, WrongEnum(key, text));
            return false;
        }

        private void AddError(string pageKey, JsonObject error)
        {
            if (outcome.Errors[pageKey] is not JsonArray errors)
            {
                errors = [];
                outcome.Errors[pageKey] = errors;
            }
            errors.Add(error);
        }

        // A group:item key the engine doesn't know; Infosys's info is "group item" (split at the first colon)
        private static JsonObject NoField(string key)
        {
            var colon = key.IndexOf(':');
            return new() { ["type"] = "no_field", ["info"] = colon < 0 ? key : $"{key[..colon]} {key[(colon + 1)..]}" };
        }

        private static JsonObject WrongValue(string key) => new() { ["type"] = "wrong_value", ["id"] = key };

        private static JsonObject WrongEnum(string key, string? value) =>
            new()
            {
                ["type"] = "wrong_enum",
                ["id"] = key,
                ["value"] = value,
            };

        private static JsonObject TooLong(string key, int max) =>
            new()
            {
                ["type"] = "too_long",
                ["id"] = key,
                ["max"] = max,
            };
    }

    // A value as the text the browser would send: a string, or a number's text. Anything else is no text.
    public static string? TextOf(JsonNode? node) =>
        node is JsonValue value
            ? value.GetValueKind() switch
            {
                JsonValueKind.String => value.GetValue<string>(),
                JsonValueKind.Number => value.ToJsonString(),
                _ => null,
            }
            : null;

    private static int? IntOf(JsonNode? node) =>
        int.TryParse(TextOf(node), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;

    private static bool TryDate(string? text, out DateOnly date) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private static bool IsTrue(Dictionary<string, JsonElement>? advanced, string name) =>
        advanced != null
        && advanced.TryGetValue(name, out var value)
        && (
            value.ValueKind == JsonValueKind.True
            || (value.ValueKind == JsonValueKind.String && value.GetString() == "true")
        );

    // PHP 8's $value == 0 for a string: true for a numeric string that is zero ("0", "0.0", " 0")
    public static bool IsLooseZero(string text) =>
        double.TryParse(
            text.Trim(),
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture,
            out var number
        )
        && number == 0;

    // PHP intval of a string: the whole number at its start ("250 kr." is 250), 0 when there is none
    public static int PhpIntval(string text)
    {
        var trimmed = text.TrimStart(' ', '\t', '\n', '\r', '\v', '\f');
        var length = 0;
        if (length < trimmed.Length && trimmed[length] is '+' or '-')
        {
            length++;
        }
        while (length < trimmed.Length && char.IsAsciiDigit(trimmed[length]))
        {
            length++;
        }
        return long.TryParse(
            trimmed[..length],
            NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture,
            out var number
        )
            ? (int)Math.Clamp(number, int.MinValue, int.MaxValue)
            : 0;
    }
}
