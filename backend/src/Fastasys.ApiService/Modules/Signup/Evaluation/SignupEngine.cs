using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
using Fastasys.ApiService.Services;
using Fastasys.ApiService.ReadProjections.Signup;
using Fastasys.ApiService.Modules.Signup.Forms;
using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Wear.Contracts;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;

namespace Fastasys.ApiService.Modules.Signup.Evaluation;

/// <summary>
/// The signup engine (the previous system SignupApiModel::applySignup): reads a signup from the public signup, checks it and works
/// out what it gives the participant (fields, tickets, food, wear, activity wishes, hero availability) and what it
/// costs, as a breakdown per page in the previous system's shape. It doesn't touch the database: the caller loads the
/// <see cref="Context"/>, and confirming (step 9d) applies the <see cref="Plan"/>.
///
/// Fixes of the previous system's bugs, agreed on 2026-11-24 (B-numbers in the signup analysis) and 2026-12-06:
/// - B2: values are checked on submit too (the previous system checked enum columns only on confirm).
/// - B3: age, Alea membership, the participant category and financial support are read from the whole signup before
///   anything else, so the order of the pages and keys doesn't matter.
/// - B5: a ticket's organizer and Alea ticks must match exactly; B6: a game master wish costs nothing; B7: a game master
///   wish on an activity without game masters is refused; B9: the GDPR consent must be given; B10: the nickname is cut
///   nowhere but may be at most 20 characters; B11: hero availability is sent by date; B16: wear costs the price for
///   the participant's own category, else the regular participant's price (the previous system's charged price).
/// - Tickets are found by their explicit fields (kind, partout, day, age group, ticks), never by name; the signup needs
///   exactly one type that fits.
/// - The parent ticket is a line in the entry part of the breakdown (the previous system's entry page overwrote it).
/// - A key is only read on the page that has it (as an item, or from the page's module), so a page that is closed
///   during the late signup can't be filled through another page.
///
/// Step 9c: the rules that only the signup plugin (fv-tilmelding) checked are checked here too (agreed 2026-11-24),
/// with the plugin's semantics (<see cref="SignupDisplayLogic"/>): display_logic, required_if, required (a value, or a
/// tick), equals, excludes, require_one(_if), the birth date's range, the hero grid and its minimum, the activities a
/// participant can pick, the junior activities, the game master and rules guide duties (B17), required wear and the
/// most of a wear type, and the caps (B8). Every open page is checked, also one that wasn't sent. What the rules close
/// is refused with an error when it is sent with a value (agreed 2026-12-06); the previous system's own warnings for disabled
/// items and pages stay.
/// </summary>
public static class SignupEngine
{
    // The previous system: misc:party1 (the sparkling wine) needs this age
    public const int WineAge = 18;

    // The previous system: a wear type without its own maximum may be ordered this many times per order
    public const int DefaultMaxWearOrder = 10;

    // The previous system: misc:extra_support / misc:secret_support buy the "Rig onkel - N00" type, N from 1 to 15
    public const int MaxSupportHundreds = 15;

    // B10 (agreed 2026-11-24): at most 20 characters (the previous system cut it at 17 bytes)
    public const int MaxNicknameLength = 20;

    // Column sizes of the previous system deltagere (tinyint)
    private const int MaxTinyUnsigned = 255;

    // The plugin's convention days, Wednesday to Sunday: entry:1–5, the hero grid's columns and the activity days
    public const int PluginDays = 5;

    // The plugin's birth date limits (logic.js check_page): from this date up to today
    public static readonly DateOnly EarliestBirthDate = new(1930, 1, 1);

    // The plugin's hard-coded ids of the together page's duty ticks (logic_activities.js check_duties)
    private const string GameMasterDuty = "together:gm";
    private const string RulesGuideDuty = "together:rules";

    // The junior page's "Junior Plus" tick, which the plugin reads by this id
    private const string JuniorPlus = "junior:plus";

    // The participant category each value of the "participant" radio gives. The previous system looked the category up by name;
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

    // The previous system deltagere.sprog values (activity_language:<value>)
    private static readonly IReadOnlyDictionary<string, ParticipantLanguage> Languages = new Dictionary<
        string,
        ParticipantLanguage
    >(StringComparer.Ordinal)
    {
        ["dansk"] = ParticipantLanguage.Danish,
        ["engelsk"] = ParticipantLanguage.English,
        ["skandinavisk"] = ParticipantLanguage.Scandinavian,
    };

    // The hero grid's time slots (hero:<date>-<slot>); the previous system stored them as the hours "7-12", "12-17", "17-24"
    private static readonly IReadOnlyDictionary<string, HeroPeriod> HeroPeriods = new Dictionary<string, HeroPeriod>(
        StringComparer.Ordinal
    )
    {
        ["morning"] = HeroPeriod.Morning,
        ["afternoon"] = HeroPeriod.Afternoon,
        ["evening"] = HeroPeriod.Evening,
    };

    // A schedule the signup offers (not cancelled, of an activity that isn't hidden or a system activity). IsFull: the
    // activity's MaxSignups is reached by other participants' wishes to play. Day: the convention day it is listed under
    // (api/signup/activities, with day_cutoff); StartsAt and EndsAt are UTC.
    public sealed record RunOption(
        int Id,
        int ActivityId,
        int? MinAge,
        int GameMastersPerTeam,
        int Price,
        bool IsFull,
        ActivityType Type,
        bool CanSignUp,
        bool IsTimeExclusive,
        ActivityLanguage GameMasterLanguage,
        int MaxSignups,
        int MaxPlayersPerTeam,
        DateOnly Day,
        DateTime StartsAt,
        DateTime EndsAt,
        IReadOnlyList<ScheduleWindow>? AdditionalBlocks = null,
        int? JuniorSignupGroupId = null,
        int? MaxAge = null
    )
    {
        public IEnumerable<ScheduleWindow> Windows => (AdditionalBlocks ?? []).Prepend(new(StartsAt, EndsAt));
    }

    // A named Junior game on one convention day. Candidate members are real runs, not a fictional
    // all-day occurrence. The participant chooses the group; allocation resolves its actual time.
    public sealed record JuniorGroupOption(int Id, int ActivityId, DateOnly Day, int MaxPlayerWishes,
        int PlayerWishes, IReadOnlyList<RunOption> Members, bool OwnAssigned = false, bool CapacityDerived = false)
    {
        public bool IsFull => (CapacityDerived || MaxPlayerWishes > 0) && PlayerWishes >= MaxPlayerWishes;
    }

    // The hero grid (config module hero): the time slots, each left out of its first Skip days, and how many cells the
    // participant must tick
    public sealed record HeroSlot(string Key, int Skip);

    public sealed record HeroGrid(int MinimumSelected, IReadOnlyList<HeroSlot> Slots);

    /// <summary>Everything the engine reads besides the signup itself</summary>
    public sealed record Context
    {
        public required IReadOnlyDictionary<string, SignupPageDefinition> Pages { get; init; }

        // The main module as the signup reads it (api/signup/config/main): the stored settings (age_kid, age_young,
        // max_junior_tickets, main_signup_only …) and the computed values the form's config rules compare
        // (current_financial_support, junior_closed …)
        public required JsonObject MainConfig { get; init; }
        public bool HasMainConfig { get; init; } = true;

        // The number of player priorities (activities' choices.prio in the signup's language)
        public required int ChoiceCount { get; init; }

        // The junior activities a junior participant must wish (activities' junior_min)
        public int JuniorMinimum { get; init; }

        // The same convention-day cutoff as the offered activity calendar.
        public int ActivityDayCutoff { get; init; }

        // The hero grid; without it, hero availability is checked against the convention's dates only
        public HeroGrid? Hero { get; init; }

        // An edit (step 9d): the values the participant's signup has now, as the load gives them (SignupPrefill), and
        // the checkboxes among them that are ticked. A new participant has none.
        public IReadOnlyDictionary<string, string> PreviousValues { get; init; } = new Dictionary<string, string>();
        public IReadOnlySet<string> PreviouslyTicked { get; init; } = new HashSet<string>();

        // An edit: the participant's tickets, also the types the staff gave that the signup doesn't offer
        public IReadOnlyList<TicketOption> OwnTickets { get; init; } = [];

        public bool IsLate { get; init; }
        public bool IsJuniorOpen { get; init; }
        // A payment-owner check performed again under the confirmation transaction and its fence.
        public bool CanRemoveOrdinaryTicketsForJunior { get; init; }
        public DateOnly? ConventionStart { get; init; }
        public DateOnly? ConventionEnd { get; init; }

        // The Danish date today, for the age when the convention start isn't set
        public DateOnly Today { get; init; }

        // Junior participants who aren't annulled (the previous system current_junior_participants)
        public int JuniorParticipantCount { get; init; }
        public int JuniorReserveCount { get; init; }

        public IReadOnlyList<TicketOption> Tickets { get; init; } = [];
        public IReadOnlySet<int> CategoryIds { get; init; } = new HashSet<int>();
        public IReadOnlySet<string> CountryCodes { get; init; } = new HashSet<string>();
        public IReadOnlySet<int> OrganizerAreaIds { get; init; } = new HashSet<int>();


        public IReadOnlyDictionary<int, ServingOption> Servings { get; init; } = new Dictionary<int, ServingOption>();
        public IReadOnlyList<FoodSignupOrderFact> RetainedFoods { get; init; } = [];
        public IReadOnlyDictionary<int, WearOption> Wear { get; init; } = new Dictionary<int, WearOption>();

        public IReadOnlyDictionary<int, WearRules.Attribute> WearAttributes { get; init; } =
            new Dictionary<int, WearRules.Attribute>();

        public IReadOnlyDictionary<int, RunOption> Runs { get; init; } = new Dictionary<int, RunOption>();
        public IReadOnlyDictionary<int, JuniorGroupOption> JuniorGroups { get; init; } = new Dictionary<int, JuniorGroupOption>();
        public IReadOnlySet<(int ActivityId, DateOnly Day)> GroupedDays { get; init; } = new HashSet<(int, DateOnly)>();
        public bool IsGroupedRun(RunOption run) => run.JuniorSignupGroupId != null ||
            GroupedDays.Contains((run.ActivityId, run.Day)) ||
            JuniorGroups.Values.Any(group => group.ActivityId == run.ActivityId && group.Day == run.Day);
    }

    public sealed record PlannedFood(int FoodTypeId, DateOnly Date);


    public sealed record PlannedWish(int ScheduleId, RunSeatRole Role, int Priority);

    public sealed record PlannedHeroAvailability(DateOnly Date, HeroPeriod Period);

    /// <summary>
    /// What the signup gives the participant besides the fields set on the participant itself. The previous system replaced the
    /// tickets and hero availability on every signup, and the food, activity wishes and wear only when their page was
    /// sent (Replaces*).
    /// </summary>
    public sealed class Plan
    {
        // The tickets the signup gives (bought, or the participant's staff-given ticket for a tick)
        public List<int> TicketTypeIds { get; } = [];

        // The participant's tickets an edit keeps although the signup doesn't give them (agreed 2026-12-07): staff-given
        // types, the bank transfer fee, and types whose tick can't be sent now. They aren't in the breakdown or the total,
        // like the previous system's kept bank fee and sparkling wine.
        public List<int> KeptTicketTypeIds { get; } = [];

        // Hero availability is replaced unless the form can't send it (no open page has the hero grid)
        public bool ReplacesHeroAvailability { get; set; }

        public List<PlannedFood> Foods { get; } = [];
        public bool ReplacesFoods { get; set; }
        public List<PlannedWearOrder> WearOrders { get; } = [];
        public bool ReplacesWearOrders { get; set; }
        public List<PlannedWish> Wishes { get; } = [];
        public List<JuniorGroupWish> JuniorGroupWishes { get; } = [];
        public bool ReplacesWishes { get; set; }
        public List<PlannedHeroAvailability> HeroAvailability { get; } = [];

        // gdpr_accept was "on"
        public bool GdprAccepted { get; set; }

        // knows_fastaval_from: the option's number; null when it wasn't sent
        public int? KnowsFastavalFrom { get; set; }

        // The previous system original_price: the signup's total
        public decimal OriginalPrice { get; set; }
    }

    /// <summary>
    /// The result in the previous system's shape: errors and breakdown lines per page ({page: [...]}), and the total.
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
    /// the breakdown and the plan. The participant's fields are set as they are read, like the previous system's applySignup.
    /// </summary>
    public static Outcome Apply(JsonObject signup, Context context, Participant participant) =>
        new Application(signup, context, participant).Run();

    // An item of a page by its infosys_id (the previous system createLookup), with its section
    private sealed record LookupEntry(
        SignupSectionDefinition Section,
        SignupItemDefinition Item,
        bool Disabled,
        bool Required,
        bool NoSubmit
    );

    // An item of the form and where it is
    private sealed record FormItem(string Page, SignupSectionDefinition Section, SignupItemDefinition Item);

    private sealed class Application(JsonObject signup, Context context, Participant participant)
        : SignupDisplayLogic.IForm
    {
        private readonly Outcome outcome = new();

        private readonly IReadOnlySet<string> hiddenPages = SignupPublicContent.HiddenPages(
            context.MainConfig,
            context.IsLate,
            context.IsJuniorOpen,
            context.Pages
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

        // An edit (agreed 2026-12-07): the participant's staff-given tickets (types the signup doesn't offer), by the
        // tick that shows them
        private readonly Dictionary<(string Key, string Value), TicketOption> staffTickets = [];

        // The form as the plugin's rules see it (9c): the values that can be read, by key; every item of the open
        // pages; and the no_submit checkboxes counted as ticked because something that only they open was sent
        private readonly Dictionary<string, string> values = new(StringComparer.Ordinal);
        private readonly Dictionary<string, FormItem> formItems = new(StringComparer.Ordinal);
        private readonly HashSet<string> inferredTicks = new(StringComparer.Ordinal);

        // What was accepted, for the modules' checks after all pages
        private readonly List<(string Key, RunOption Run, int Choice, int? GroupId)> acceptedWishes = [];
        private readonly Dictionary<int, int> orderedWear = [];
        private readonly HashSet<int> retainedIssuedWear = [];
        private int heroCells;

        private bool IsOrganizer => categoryId == ParticipantCategory.OrganizerId;

        private bool IsJunior => categoryId == ParticipantCategory.JuniorId;
        private bool JuniorAgeEligible => context.ConventionStart.HasValue && age is >= 6 and < 15;

        private bool ExplicitJuniorOnly => IsJunior && context.IsJuniorOpen && !context.IsLate
            && !IsTicked(JuniorPlus) && values.TryGetValue(JuniorPlus, out var plus) && plus == "off";

        private static bool IsOrdinaryAdmissionOrLodging(TicketOption ticket) =>
            ticket.Kind is TicketKind.Entrance or TicketKind.Sleeping or TicketKind.Mattress;

        private bool RemovesOrdinaryTickets => ExplicitJuniorOnly && context.OwnTickets.Any(IsOrdinaryAdmissionOrLodging);

        private bool CanRemoveOrdinaryTickets => context.CanRemoveOrdinaryTicketsForJunior
            && participant.AmountPaid == 0 && participant.CheckedInAt == null && !participant.IsActivityLocked
            && !participant.IsAnnulled && !participant.WearOrders.Any(order => order.IsReceived)
            && participant.Foods.Count == 0 && context.RetainedFoods.Count == 0
            && context.OwnTickets.Where(IsOrdinaryAdmissionOrLodging).All(ticket => ticket.IsOfferedInSignup);

        // An edit by a participant whose category staff gave and the form doesn't offer (Fastasys: Freeloader). The
        // signup's rules treat them as no particular category, and their wear prices are their category's.
        private bool HasStaffCategory =>
            participant.Id != 0
            && context.PreviousValues.ContainsKey("participant")
            && !CategoryByValue.Values.Contains(participant.CategoryId);

        public Outcome Run()
        {
            // Missing operator-owned policy is not the same as zero age limits or unlimited tickets.
            if (!context.HasMainConfig)
            {
                AddError("practical", new JsonObject { ["type"] = "signup_config_missing" });
                return outcome;
            }
            ReadAhead();
            if (context.IsLate && IsJunior && !IsPreviousValue("participant", "Juniordeltager"))
            {
                AddError("practical", new JsonObject { ["type"] = "late_selection_closed", ["id"] = "participant", ["value"] = "Juniordeltager" });
                return outcome;
            }
            ReadForm();

            foreach (var own in context.OwnTickets.Where(own => !own.IsOfferedInSignup).OrderBy(own => own.Id))
            {
                if (TickOf(own, context.ConventionStart) is { } tick)
                {
                    staffTickets.TryAdd(tick, own);
                }
            }

            // The parent ticket (the previous system: category 11), picked before the pages so the entry page has its line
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

            RetainWearWhenUnavailable();
            CheckForm();
            Finish();
            outcome.Plan.OriginalPrice = outcome.Total;
            return outcome;
        }

        // --- Reading ahead (B3) ---

        private IReadOnlyList<decimal> retainedFoodPrices = [];

        private void ReadAhead()
        {
            DateOnly? birthDate = null;
            var foodOrders = new List<((string Page, string Key) Id, FoodOrder Order)>();

            foreach (var (pageKey, key, value) in ReadableItems())
            {
                var text = TextOf(value);
                if (text != null)
                {
                    values[key] = text;
                }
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
                                    new FoodOrder(
                                        FoodDates.OrderDate(food.Serving.Date),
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

            var (prices, breakfastsLeft, dinnersLeft) = MealPriceRules.FoodPrices(
                foodOrders.Select(order => order.Order).Concat(context.RetainedFoods.Select(row => row.Order)).ToList(),
                financialSupport
            );
            for (var i = 0; i < foodOrders.Count; i++)
            {
                foodPrices[foodOrders[i].Id] = prices[i];
            }
            retainedFoodPrices = prices.Skip(foodOrders.Count).ToArray();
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
                    if (key == SignupPublicContent.RetiredOwnGameKey
                        || (lookup.TryGetValue(key, out var entry) && entry.Disabled)
                        || !BelongsTo(page, lookup, key))
                    {
                        continue;
                    }
                    yield return (pageKey, key, value);
                }
            }
        }

        // --- The form's rules (9c) ---

        // The pages in the page list, in their order
        private IEnumerable<KeyValuePair<string, SignupPageDefinition>> PagesInOrder() =>
            context
                .Pages.Where(page => !hiddenPages.Contains(page.Key))
                .OrderBy(page => page.Value.Order)
                .ThenBy(page => page.Key, StringComparer.Ordinal);

        private void ReadForm()
        {
            foreach (var (pageKey, page) in PagesInOrder())
            {
                foreach (var section in page.Sections ?? [])
                {
                    foreach (var item in section.Items ?? [])
                    {
                        if (item.FieldKey is { } id)
                        {
                            formItems.TryAdd(id, new FormItem(pageKey, section, item));
                        }
                    }
                }
            }

            // The plugin never sends a no_submit checkbox (together:hero, use_nickname …). It opens a part of the form
            // with one ({"type": "checkbox", "input": <it>, "status": "normal"}), and that part sends its inputs only
            // while it is open; so the tick counts when anything in that part was sent.
            foreach (var (pageKey, page) in PagesInOrder())
            {
                if (signup[pageKey] is not JsonObject sent)
                {
                    continue;
                }

                var lookup = Lookup(pageKey, page);
                foreach (var section in page.Sections ?? [])
                {
                    var sectionSent = sent.Any(entry =>
                        entry.Value != null
                        && (
                            lookup.TryGetValue(entry.Key, out var item)
                                ? ReferenceEquals(item.Section, section)
                                : IsModuleKey(section.Module, entry.Key)
                        )
                    );
                    if (sectionSent)
                    {
                        InferTicks(section.Advanced);
                    }

                    foreach (var item in section.Items ?? [])
                    {
                        if (item.FieldKey is { } id && sent[id] != null)
                        {
                            InferTicks(item.Advanced);
                        }
                    }
                }
            }
        }

        private void InferTicks(Dictionary<string, JsonElement>? advanced)
        {
            if (Advanced(advanced, "display_logic") is not { ValueKind: JsonValueKind.Array } rules)
            {
                return;
            }

            foreach (var rule in rules.EnumerateArray())
            {
                if (
                    rule.ValueKind == JsonValueKind.Object
                    && Text(rule, "type") == "checkbox"
                    && Text(rule, "status") == SignupDisplayLogic.Normal
                    && Text(rule, "input") is { } input
                    && formItems.TryGetValue(input, out var opener)
                    && opener.Item.Type == "checkbox"
                    && IsTrue(opener.Item.Advanced, "no_submit")
                )
                {
                    inferredTicks.Add(input);
                }
            }
        }

        // An input that wasn't sent is empty; one the form doesn't have is undefined
        public JsValue ValueOf(string inputId) =>
            values.TryGetValue(inputId, out var text) ? JsValue.Of(text)
            : formItems.ContainsKey(inputId) ? JsValue.Of(string.Empty)
            : JsValue.Undefined;

        public bool IsTicked(string inputId) =>
            (values.TryGetValue(inputId, out var text) && text == "on") || inferredTicks.Contains(inputId);

        public bool WasTicked(string inputId) => context.PreviouslyTicked.Contains(inputId);

        private bool IsPreviousValue(string key, string value) =>
            context.PreviousValues.TryGetValue(key, out var previous) && previous == value;

        public int Age => age ?? 0;

        public JsValue Config(string key) =>
            context.MainConfig.TryGetPropertyValue(key, out var value) ? JsValue.From(value) : JsValue.Undefined;

        // The status a part's display_logic gives it; "normal" without rules
        private JsValue Status(Dictionary<string, JsonElement>? advanced, string? ownId = null) =>
            Advanced(advanced, "display_logic") is { } rules
                ? SignupDisplayLogic.Evaluate(rules, JsValue.Of(SignupDisplayLogic.Normal), this, ownId)
                : JsValue.Of(SignupDisplayLogic.Normal);

        // A page in the page list is open while its rules leave it "normal"; any other status disables it
        private bool IsPageOpen(string pageKey, SignupPageDefinition page) =>
            !hiddenPages.Contains(pageKey) && Status(page.Advanced).Is(SignupDisplayLogic.Normal);

        // A section's inputs are enabled only while it is "normal"
        private bool IsSectionOpen(SignupSectionDefinition? section) =>
            section == null || Status(section.Advanced).Is(SignupDisplayLogic.Normal);

        // "disabled" and "hidden" disable an item or a choice; "required" only marks it
        private static bool Closes(JsValue status) =>
            status.Is(SignupDisplayLogic.Disabled) || status.Is(SignupDisplayLogic.Hidden);

        private bool IsItemClosed(SignupItemDefinition item) => Closes(Status(item.Advanced, item.FieldKey));

        // An item's input or a module's key, as the plugin has it enabled on an open page
        private bool IsInputOpen(
            SignupPageDefinition page,
            IReadOnlyDictionary<string, LookupEntry> lookup,
            string key
        ) =>
            lookup.TryGetValue(key, out var entry)
                ? IsSectionOpen(entry.Section) && !IsItemClosed(entry.Item)
                : IsSectionOpen(page.Sections?.FirstOrDefault(section => IsModuleKey(section.Module, key)));

        // An item the plugin has enabled, wherever it is
        private bool IsEnabled(FormItem formItem)
        {
            var page = context.Pages[formItem.Page];
            return IsPageOpen(formItem.Page, page)
                && IsSectionOpen(formItem.Section)
                && !IsItemClosed(formItem.Item)
                && !(
                    Lookup(formItem.Page, page).TryGetValue(formItem.Item.FieldKey!, out var entry) && entry.Disabled
                );
        }

        // A choice of a radio or select item closed by its rules, or during the late signup by main's
        // main_signup_only.options (the previous system getPage's disabled_options)
        private bool IsOptionClosed(string pageKey, SignupItemDefinition item, string value)
        {
            if (item.FieldKey == "participant" && value == "Juniordeltager"
                && (context.IsLate || !context.IsJuniorOpen || !JuniorAgeEligible))
                return true;
            if (
                context.IsLate
                && context.MainConfig["main_signup_only"] is JsonObject signupOnly
                && signupOnly["options"] is JsonObject options
                && options[pageKey] is JsonObject pageOptions
                && pageOptions[item.FieldKey!] is JsonArray late
                && late.Any(node => TextOf(node) == value)
            )
            {
                return true;
            }

            return item.Options?.Any(option => option.Value == value && Closes(Status(option.Advanced))) == true;
        }

        // A select offers its options and then its range (render.js render_select_input); a radio its options
        private static bool IsChoice(SignupItemDefinition item, string value)
        {
            if (item.Options?.Any(option => option.Value == value) == true)
            {
                return true;
            }

            if (
                item.Type != "select"
                || Advanced(item.Advanced, "range") is not { ValueKind: JsonValueKind.Object } range
                || !int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
                || number.ToString(CultureInfo.InvariantCulture) != value
            )
            {
                return false;
            }

            var start = range.GetProperty("start").GetInt32();
            var end = range.GetProperty("end").GetInt32();
            var step = range.TryGetProperty("step", out var given) ? given.GetInt32() : 1;
            return number >= start && number <= end && (number - start) % step == 0;
        }

        // A value that would change something: not "", "off" or an empty list (an open input sends those too)
        private static bool Matters(JsonNode? value) =>
            value switch
            {
                null => false,
                JsonArray list => list.Count > 0,
                JsonValue => TextOf(value) is not ("" or "off"),
                _ => true,
            };

        // --- Pages ---

        private void ApplyPage(string pageKey, JsonNode? pageNode)
        {
            // The previous system: a page closed during the late signup is skipped with a warning; here also the junior page before
            // the junior signup opens (the pages the page list leaves out)
            if (hiddenPages.Contains(pageKey))
            {
                if (context.IsLate && SignupPublicContent.IsLateRestrictedPage(pageKey, context.Pages.GetValueOrDefault(pageKey))
                    && (pageNode is not JsonObject lateItems || lateItems.Any(entry => Matters(entry.Value))))
                {
                    AddError(pageKey, new JsonObject { ["type"] = "late_selection_closed", ["info"] = pageKey });
                    return;
                }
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

            // 9c: the plugin doesn't send a page its rules close; one sent with a value is refused (agreed 2026-12-06)
            if (!IsPageOpen(pageKey, page))
            {
                if (items.Any(entry => Matters(entry.Value)))
                {
                    AddError(pageKey, new JsonObject { ["type"] = "page_disabled", ["info"] = pageKey });
                }
                return;
            }

            // The previous system removed the participant's food, activity wishes and wear when their page was sent
            switch (pageKey)
            {
                case "food":
                    outcome.Plan.ReplacesFoods = true;
                    break;
                case "activity":
                    outcome.Plan.ReplacesWishes = true;
                    break;
            }

            var lookup = Lookup(pageKey, page);
            var entries = new JsonArray();
            var pageTotal = 0m;

            if (pageKey == "entry" && parentTicket != null)
            {
                entries.Add(ParentLine());
                pageTotal += parentTicket.Price;
                parentLineAdded = true;
            }

            // The legacy client sent a fixed "on" for configured hidden
            // tickets. Quote, review and confirmation must apply the same
            // automatic line even when a client does not send that field.
            var automaticTicket = pageKey switch
            {
                "entry" => "misc:ticket_fee",
                "junior" => "junior:entrance",
                _ => null,
            };
            if (automaticTicket is not null
                && lookup.TryGetValue(automaticTicket, out var automatic)
                && automatic.Item.Type == "hidden"
                && !automatic.Disabled
                && !automatic.NoSubmit
                && IsInputOpen(page, lookup, automaticTicket))
            {
                items = (JsonObject)items.DeepClone();
                items[automaticTicket] = "on";
            }

            foreach (var (key, value) in items)
            {
                // Ignore game_id sent by an older form or an already saved draft.
                // Null isn't sent (isset), as for required items above.
                if (value == null || key == SignupPublicContent.RetiredOwnGameKey)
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

                // 9c: an input the rules close (itself or its section) isn't sent by the plugin, unless the plugin left
                // it enabled; with a value it is refused
                if (!IsInputOpen(page, lookup, key))
                {
                    if (Matters(value))
                    {
                        AddError(pageKey, new JsonObject { ["type"] = "input_disabled", ["id"] = key });
                    }
                    continue;
                }

                // A radio or select sends one of its choices, and not one its rules close (the caps, B8). A category
                // staff gave isn't a choice; ApplyCategory checks it.
                if (
                    entry?.Item.Type is "radio" or "select"
                    && TextOf(value) is { } chosen
                    && !(key == "participant" && HasStaffCategory)
                )
                {
                    if (!IsChoice(entry.Item, chosen))
                    {
                        AddError(pageKey, WrongEnum(key, chosen));
                        continue;
                    }
                    // An edit may keep the choice the participant has (agreed 2026-12-07), e.g. Juniordeltager when the
                    // junior tickets are gone or in the late signup; the plugin silently switched it to Deltager
                    if (IsOptionClosed(pageKey, entry.Item, chosen)
                        && (!IsPreviousValue(key, chosen) || (key == "participant" && chosen == "Juniordeltager" && !JuniorAgeEligible)))
                    {
                        AddError(
                            pageKey,
                            new JsonObject
                            {
                                ["type"] = "option_disabled",
                                ["id"] = key,
                                ["value"] = chosen,
                            }
                        );
                        continue;
                    }
                }

                pageTotal += ApplyItem(pageKey, lookup, key, value, entries);
            }

            if (financialSupport && financialSupportPage == pageKey)
            {
                // The previous system: none of the free meals used is an error, and any left over a warning
                if (freeBreakfastsLeft == MealPriceRules.FreeBreakfasts && freeDinnersLeft == MealPriceRules.FreeDinners)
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
        private void AddFirstLine(string pageKey, JsonObject line, decimal price) =>
            AddLine(pageKey, line, price, true);

        // Puts a line first or last (before the sub_total) in a page's breakdown, joining what the page already has
        private void AddLine(string pageKey, JsonObject line, decimal price, bool first)
        {
            if (outcome.Categories[pageKey] is not JsonArray entries)
            {
                AddCategory(pageKey, [line], price);
                return;
            }

            var subTotal = entries.OfType<JsonObject>().FirstOrDefault(entry => TextOf(entry["key"]) == "sub_total");
            entries.Insert(
                first ? 0
                    : subTotal == null ? entries.Count
                    : entries.IndexOf(subTotal),
                line
            );
            if (subTotal != null)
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

            // The previous system: an unticked checkbox ("off") is skipped
            if (text == "off")
            {
                return 0;
            }

            var group = key[..colon];
            var item = key[(colon + 1)..];
            // Junior-only is an admission policy, not merely a designer display condition.
            if (IsJunior && !IsTicked(JuniorPlus) && Matters(value)
                && (group is "entry" or "sleeping" or "sleeping_area" or "food" || key == "misc:mattres"))
            {
                AddError(pageKey, new JsonObject { ["type"] = "input_disabled", ["id"] = key });
                return 0;
            }
            if (IsJunior && key == "misc:mattres" && text == "on")
            {
                AddError(pageKey, new JsonObject { ["type"] = "input_disabled", ["id"] = key });
                return 0;
            }
            var line = new JsonObject { ["key"] = key, ["value"] = text };
            decimal price;
            switch (group)
            {
                case "junior":
                    if (!ApplyJunior(pageKey, key, item, text, out price))
                        return 0;
                    break;
                case "entry":
                    if (!IsOn(pageKey, key, text))
                        return 0;
                    if (!UseStaffTicket(key, text, out price) && !ApplyEntry(pageKey, key, item, text, out price))
                        return 0;
                    break;
                case "sleeping":
                    if (!IsOn(pageKey, key, text))
                        return 0;
                    if (!UseStaffTicket(key, text, out price) && !ApplySleeping(pageKey, key, item, text, out price))
                        return 0;
                    break;
                case "sleeping_area":
                    if (!IsOn(pageKey, key, text))
                        return 0;
                    if (!SleepingAreaValues.TryRead(item, out var area))
                    {
                        AddError(pageKey, new JsonObject { ["type"] = "unknown_sleeping_area", ["id"] = key });
                        return 0;
                    }
                    // Keep the organizer restriction even if a customized form omitted its display rule.
                    if (
                        (area == SleepingArea.Organizer
                            && (categoryId ?? (participant.Id != 0 ? participant.CategoryId : null))
                                != ParticipantCategory.OrganizerId)
                        || ((IsJunior || (age < ageKid && HasFamilyLodging(pageKey))) && area != SleepingArea.Family)
                    )
                    {
                        AddError(pageKey, new JsonObject { ["type"] = "input_disabled", ["id"] = key });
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
                case "activity-group":
                    if (!ApplyJuniorGroup(pageKey, key, item, text, line, out price))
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
                    // The previous system: an empty note isn't shown in the breakdown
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
                // The previous system normalized both on every save (Deltagere::normalizePhone / normalizeEmail)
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
                "knows_fastaval_from" => SetKnowsFastavalFrom(pageKey, lookup, key, text),
                _ => UnknownField(pageKey, key),
            };

            // The previous system: empty, 0 and unticked fields aren't shown in the breakdown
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
            // An edit keeps a category staff gave (the user, 2026-12-07): the form sends back the value the load gave
            // (the category's name), and can't change it. The previous system set the category the form sent, so a Freeloader who
            // edited became a Deltager.
            if (HasStaffCategory)
            {
                if (IsPreviousValue(key, text))
                {
                    return true;
                }
                AddError(
                    pageKey,
                    new JsonObject
                    {
                        ["type"] = "option_disabled",
                        ["id"] = key,
                        ["value"] = text,
                    }
                );
                return false;
            }

            if (!CategoryByValue.TryGetValue(text, out var category) || !context.CategoryIds.Contains(category))
            {
                AddError(pageKey, WrongEnum(key, text));
                return false;
            }

            if (category == ParticipantCategory.JuniorId
                && (!JuniorAgeEligible || (!IsPreviousValue(key, text) && (context.IsLate || !context.IsJuniorOpen))))
            {
                AddError(pageKey, new JsonObject { ["type"] = "option_disabled", ["id"] = key, ["value"] = text });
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

        // An empty birth date means unknown. 9c, the plugin's check (logic.js check_page): a yyyy-mm-dd date from
        // 1930-01-01 up to today. The plugin's today is the UTC date; here it is the Danish one.
        private bool SetBirthDate(string pageKey, string key, string text)
        {
            if (text.Length == 0)
            {
                participant.BirthDate = null;
                return true;
            }

            var error =
                !TryDate(text, out var date) ? "invalid_date"
                : date < EarliestBirthDate ? "date_too_old"
                : date > context.Today ? "date_too_future"
                : null;
            if (error != null)
            {
                AddError(pageKey, new JsonObject { ["type"] = error, ["id"] = key });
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

        // A checkbox: "on" or "off" (B2; the previous system's enum check on confirm turned them into ja/nej)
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

        // A whole number from 0 to 255 (the previous system tinyint). Empty is 0 (the previous system's rule for int columns), or none where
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

        // "How did you hear about Fastaval": one of the item's option numbers, empty is 0 (the previous system's default)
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

        // The previous system's pronoun module: "ask", or one or two codes. "none" (the previous system's default) is refused: pronouns are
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
                        ["id"] = key,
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
        private TicketAgeGroup? OwnAgeGroup => TicketSelection.AgeGroup(age, ageKid, ageYoung);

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
            var candidates = TicketSelection.Matching(context.Tickets, fits, ownGroup);
            if (candidates.Count == 1)
            {
                return candidates[0];
            }

            details["type"] = candidates.Count == 0 ? "no_entry" : "several_entries";
            details["info"] = info;
            // Keep the legacy descriptive info, and identify the actual form field for inline errors.
            var fieldKey = info.Split(' ', 2)[0];
            if (fieldKey.Contains(':')) details["id"] = fieldKey;
            AddError(pageKey, details);
            return null;
        }

        // Agreed 2026-12-07: a ticket the staff gave (a type the signup doesn't offer) is the participant's ticket for the
        // tick that shows it, so the signup doesn't sell them a second one. It costs what the type costs.
        private bool UseStaffTicket(string key, string value, out decimal price)
        {
            price = 0;
            if (!staffTickets.TryGetValue((key, value), out var own))
            {
                return false;
            }
            outcome.Plan.TicketTypeIds.Add(own.Id);
            price = own.Price;
            return true;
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
                        type => TicketSelection.FitsEntrance(type, true, null, adultEnough && isAlea, adultEnough && IsOrganizer),
                        OwnAgeGroup,
                        details
                    ),
                    out price
                );
            }

            // A day ticket is never an Alea or organizer type (the previous system: Indgang - Enkelt or GRATIST Dagsbillet)
            var day = ConventionDay(item);
            return AddTicket(
                PickTicket(
                    pageKey,
                    $"{key} {text}",
                    type => TicketSelection.FitsEntrance(type, false, day, false, false),
                    OwnAgeGroup,
                    details
                ),
                out price
            );
        }

        private const string FamilyLodgingField = "sleeping_area:family";

        private bool HasFamilyLodging(string pageKey) =>
            formItems.TryGetValue(FamilyLodgingField, out var item) && item.Page == pageKey;

        // sleeping:partout or sleeping:<day number>. Alea membership plays no part (agreed 2026-12-06).
        private bool ApplySleeping(string pageKey, string key, string item, string text, out decimal price)
        {
            price = 0;
            if (!NeedsAge(pageKey, key))
            {
                return false;
            }

            // The configured Family option is tied to the all-nights ticket. Do not silently sell a child a
            // standard bed or single night when the entry form offers lodging exclusively in FastaFamily.
            var family =
                item == "partout"
                && formItems.TryGetValue(FamilyLodgingField, out var familyItem)
                && familyItem.Page == pageKey
                && (
                    IsEnabled(familyItem)
                        ? TextOf(signup[pageKey]?[FamilyLodgingField]) == "on"
                        : participant.Id != 0 && WasTicked(FamilyLodgingField)
                );
            if ((IsJunior || (age < ageKid && HasFamilyLodging(pageKey))) && !family)
            {
                AddError(pageKey, new JsonObject { ["type"] = "family_sleeping_required", ["id"] = key });
                return false;
            }

            var details = new JsonObject { ["organizer"] = IsOrganizer };
            if (item == "partout")
            {
                var organizer = !family && age >= ageKid && IsOrganizer;
                return AddTicket(
                    PickTicket(
                        pageKey,
                        $"{key} {text}",
                        type => TicketSelection.FitsSleeping(type, true, null, family, organizer)
                            && (!IsJunior || type.AgeGroup == TicketAgeGroup.Child),
                        IsJunior ? TicketAgeGroup.Child : OwnAgeGroup,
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
                    type => TicketSelection.FitsSleeping(type, false, day, false, false),
                    OwnAgeGroup,
                    details
                ),
                out price
            );
        }

        // Day number N (1 = the first day) as a date: the previous system added N - 1 days to con.start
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
                    if (!IsJunior)
                    {
                        AddError(pageKey, new JsonObject { ["type"] = "input_disabled", ["id"] = key });
                        return false;
                    }
                    if (UseStaffTicket(key, text, out price))
                        return true;
                    // Existing reservations are preserved on edit. New signups cannot bypass the manual offer process.
                    var maxJunior = SignupPublicContent.NumberOf(context.MainConfig["max_junior_tickets"]);
                    var maxReserve = SignupPublicContent.NumberOf(context.MainConfig["max_junior_reserve"]);
                    var capacity = new JuniorCapacity(context.JuniorParticipantCount, context.JuniorReserveCount);
                    var hasJunior = context.OwnTickets.Any(own => own.Kind == TicketKind.Junior);
                    var hasReserve = context.OwnTickets.Any(own => own.Kind == TicketKind.JuniorReserve);
                    if (!hasJunior && !hasReserve && capacity.Closed(maxJunior, maxReserve))
                    {
                        AddError(pageKey, new JsonObject { ["type"] = "input_disabled", ["id"] = key });
                        return false;
                    }
                    var kind = hasReserve || (!hasJunior && capacity.RequiresReserve(maxJunior))
                        ? TicketKind.JuniorReserve : TicketKind.Junior;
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

                // The previous system read it into a variable it never used; only the client uses it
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

            // A staff-given ticket for the tick needs none of the checks below
            if (text == "on" && UseStaffTicket(key, text, out price))
            {
                return true;
            }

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

                // The previous system: no ticket fee for children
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
        // Below 100 nothing is bought and nothing shown (the previous system).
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
            var amount = (hundreds * 100).ToString(CultureInfo.InvariantCulture);
            if (UseStaffTicket(key, amount, out price))
            {
                return true;
            }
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
        // The previous system sent a weekday number and counted from con.start as if it were a Wednesday (B11).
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

            // 9c: the plugin's grid (module_hero.js) has the five days from the convention's start, and the config's
            // time slots, each left out of its first "skip" days (no Wednesday morning)
            if (context.Hero is { } grid && context.ConventionStart is { } start)
            {
                var day = date.DayNumber - start.DayNumber + 1;
                if (day > PluginDays)
                {
                    AddError(pageKey, new JsonObject { ["type"] = "unknown_day", ["info"] = key });
                    return false;
                }
                var slot = grid.Slots.FirstOrDefault(candidate => candidate.Key == item[(dash + 1)..]);
                if (slot == null || day <= slot.Skip)
                {
                    AddError(pageKey, new JsonObject { ["type"] = "unknown_time", ["info"] = key });
                    return false;
                }
            }

            outcome.Plan.HeroAvailability.Add(new PlannedHeroAvailability(date, period));
            heroCells++;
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
            if (
                !int.TryParse(item, NumberStyles.None, CultureInfo.InvariantCulture, out var scheduleId)
                || !context.Runs.TryGetValue(scheduleId, out var run)
            )
            {
                AddError(pageKey, new JsonObject { ["type"] = "no_run", ["info"] = $"{key} {text}" });
                return false;
            }
            if (context.IsGroupedRun(run))
            {
                AddError(pageKey, ActivityError("grouped_run", run, key));
                return false;
            }
            return ApplyActivityChoice(pageKey, key, text, line, run, null, out price);
        }

        private bool ApplyJuniorGroup(string pageKey, string key, string item, string text, JsonObject line, out decimal price)
        {
            price = 0;
            if (!int.TryParse(item, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                || !context.JuniorGroups.TryGetValue(id, out var group)
                || group.Members.Count == 0)
            {
                AddError(pageKey, new JsonObject { ["type"] = "no_run", ["id"] = key, ["module"] = "activities" });
                return false;
            }
            if (acceptedWishes.Any(wish => wish.GroupId == id))
            {
                AddError(pageKey, WrongValue(key));
                return false;
            }
            // One valid alternative is sufficient; it does not reserve that run. Preserve the
            // original continuation/attendance error if none of the alternatives is eligible.
            var member = group.Members.FirstOrDefault(run => ActivityOfferRefusal(run) == null
                && (run.AdditionalBlocks ?? []).All(block => IsAttending(SignupPublicContent.ConventionDay(block.StartsAt, context.ActivityDayCutoff))))
                ?? group.Members[0];
            if (group.CapacityDerived && group.MaxPlayerWishes == 0)
            {
                AddError(pageKey, ActivityError("full_run", member, key));
                return false;
            }
            // Cancellation or a staff capacity reduction must not erase an existing participant's preference.
            // Only an existing player wish may keep its place in an over-capacity logical group.
            var previousPlayer = context.PreviousValues.TryGetValue(key, out var previous)
                && int.TryParse(previous, NumberStyles.None, CultureInfo.InvariantCulture, out var oldChoice)
                && oldChoice > 0 && (oldChoice <= context.ChoiceCount || oldChoice == context.ChoiceCount + 2)
                && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var newChoice)
                && newChoice > 0 && (newChoice <= context.ChoiceCount || newChoice == context.ChoiceCount + 2 && oldChoice == newChoice);
            return ApplyActivityChoice(pageKey, key, text, line, member with
            {
                IsFull = group.IsFull && !(group.CapacityDerived && previousPlayer),
                MaxSignups = group.MaxPlayerWishes,
            }, id, out price);
        }

        private bool ApplyActivityChoice(string pageKey, string key, string text, JsonObject line, RunOption run,
            int? groupId, out decimal price)
        {
            price = 0;
            var choiceCount = context.ChoiceCount;
            if (
                !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var choice)
                || choice < 1
                || choice > choiceCount + 2
            )
            {
                AddError(pageKey, WrongValue(key));
                return false;
            }

            // 9c: the plugin disables the runs it doesn't offer this participant (logic_activities.js on_page)
            if (ActivityOfferRefusal(run) is { } refusal)
            {
                AddError(pageKey, refusal == "input_disabled"
                    ? new JsonObject { ["type"] = refusal, ["id"] = key }
                    : ActivityError(refusal, run, key));
                return false;
            }

            // Every continuation must be on a convention day the participant attends. A late-night
            // continuation before the configured cutoff still belongs to the previous day.
            var missingDay = (run.AdditionalBlocks ?? []).Select(block => SignupPublicContent.ConventionDay(block.StartsAt, context.ActivityDayCutoff))
                .Where(day => !IsAttending(day)).Select(day => (DateOnly?)day).FirstOrDefault();
            if (missingDay is { } day)
            {
                var error = ActivityError("continuation_attendance", run, key);
                error["day"] = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                AddError(pageKey, error);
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
                            ["id"] = key,
                            ["age"] = age,
                            ["min_age"] = minAge,
                            ["activity"] = run.ActivityId,
                            ["module"] = "activities",
                        }
                    );
                    return false;
                }
            }

            if (run.MaxAge is { } maxAge)
            {
                if (!NeedsAge(pageKey, key))
                    return false;
                if (age > maxAge)
                {
                    AddError(pageKey, new JsonObject
                    {
                        ["type"] = "age_max",
                        ["id"] = key,
                        ["age"] = age,
                        ["max_age"] = maxAge,
                        ["activity"] = run.ActivityId,
                        ["module"] = "activities",
                    });
                    return false;
                }
            }

            // Keep the own-game restriction for designer links that staff or the old signup already recorded.
            if (run.Type == ActivityType.BoardGame && participant.GameActivityId == run.ActivityId)
            {
                AddError(pageKey, ActivityError("designer_own_game", run, key));
                return false;
            }

            // A full run only takes game masters
            if (run.IsFull && choice != choiceCount + 1)
            {
                AddError(
                    pageKey,
                    new JsonObject
                    {
                        ["type"] = "full_run",
                        ["id"] = key,
                        ["activity"] = run.ActivityId,
                        ["module"] = "activities",
                    }
                );
                return false;
            }

            // 9c: an activity for no players (0 players per team and no maximum of signups) only takes game masters
            if (run.MaxSignups == 0 && run.MaxPlayersPerTeam == 0 && choice != choiceCount + 1)
            {
                AddError(pageKey, ActivityError("game_masters_only", run, key));
                return false;
            }

            var plays = choice <= choiceCount || choice == choiceCount + 2;
            var runsIt = choice > choiceCount;
            if (runsIt && !ActivitySignupRules.CanWish(RunSeatRole.GameMaster, run.GameMastersPerTeam))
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

            // 9c: a game master is age_kid or older and speaks the game master language (check_gm)
            if (runsIt && Age < ageKid)
            {
                var error = ActivityError("game_master_age", run, key);
                error["min_age"] = ageKid;
                AddError(pageKey, error);
                return false;
            }
            if (runsIt && !SpeaksGameMasterLanguage(run))
            {
                AddError(pageKey, ActivityError("game_master_language", run, key));
                return false;
            }

            acceptedWishes.Add((key, run, choice, groupId));
            if (groupId is { } group)
            {
                if (runsIt)
                    outcome.Plan.JuniorGroupWishes.Add(new JuniorGroupWish(group, RunSeatRole.GameMaster, 0));
                if (plays)
                    outcome.Plan.JuniorGroupWishes.Add(new JuniorGroupWish(group, RunSeatRole.Player, runsIt ? 1 : choice));
            }
            else
            {
                if (runsIt)
                    outcome.Plan.Wishes.Add(new PlannedWish(run.Id, RunSeatRole.GameMaster, 0));
                if (plays)
                    outcome.Plan.Wishes.Add(new PlannedWish(run.Id, RunSeatRole.Player, runsIt ? 1 : choice));
            }

            line["value"] = choice;
            // B6: only a wish to play costs the activity's price
            price = plays ? run.Price : 0;
            return true;
        }

        // The runs the plugin offers (participant_filter, age_filter is age_min above, day_filter); a run without signup
        // has no choice at all. A junior sees only junior activities; with Junior Plus everything except ordinary runs that
        // intersect the day's relevant Junior programme; anyone else everything but junior activities.
        private string? ActivityOfferRefusal(RunOption run)
        {
            if (!run.CanSignUp) return "input_disabled";

            if (IsJunior && !IsTicked(JuniorPlus))
            {
                if (run.Type != ActivityType.Junior) return "input_disabled";
            }
            else if (IsJunior)
            {
                if (run.Type != ActivityType.Junior)
                {
                    var juniorRuns = context.Runs.Values.Where(other => !context.IsGroupedRun(other))
                        .Concat(context.JuniorGroups.Values.SelectMany(group => group.Members))
                        .Where(other => other.Type == ActivityType.Junior && other.CanSignUp
                            && (age == null || ((other.MinAge == null || age >= other.MinAge) && (other.MaxAge == null || age <= other.MaxAge))))
                        .ToArray();
                    // Preserve actual continuation errors. The additional envelope protects the entire
                    // relevant Junior programme that day, including breaks, from ordinary wishes only.
                    if (juniorRuns.FirstOrDefault(other => Overlaps(run, other)) is { } conflict)
                        return run.AdditionalBlocks is { Count: > 0 } || conflict.AdditionalBlocks is { Count: > 0 }
                            ? "junior_continuation_overlap" : "input_disabled";
                    if (JuniorProgrammeEnvelopes(juniorRuns).Any(envelope => run.Windows.Any(window =>
                        ActivitySignupRules.Overlaps(window.StartsAt, window.EndsAt, envelope.StartsAt, envelope.EndsAt))))
                        return run.AdditionalBlocks is { Count: > 0 } ? "junior_continuation_overlap" : "input_disabled";
                }
            }
            else if (run.Type == ActivityType.Junior) return "input_disabled";

            return IsAttending(run.Day) ? null : "input_disabled";
        }

        // This is a signup restriction, never an allocated time or extra Junior activity. A crossing
        // window contributes to each relevant day. Only consider days containing an actual boundary:
        // if a window covers an entire intervening day, that day is already blocked by the real window.
        private IEnumerable<ScheduleWindow> JuniorProgrammeEnvelopes(IEnumerable<RunOption> runs)
        {
            var windows = runs.SelectMany(run => run.Windows)
                .Where(window => window.EndsAt > window.StartsAt)
                .Select(window => new
                {
                    Window = window,
                    FirstDay = SignupPublicContent.ConventionDay(window.StartsAt, context.ActivityDayCutoff),
                    LastDay = SignupPublicContent.ConventionDay(window.EndsAt.AddTicks(-1), context.ActivityDayCutoff),
                }).ToArray();
            return windows.SelectMany(window => new[] { window.FirstDay, window.LastDay }).Distinct()
                .Select(day =>
                {
                    var relevant = windows.Where(window => window.FirstDay <= day && window.LastDay >= day).ToArray();
                    return new ScheduleWindow(relevant.Min(window => window.Window.StartsAt), relevant.Max(window => window.Window.EndsAt));
                });
        }

        // FVSignup.attending_day: a junior is there on the convention's Saturday and, without junior plus, on no other
        // day (the plugin said day 4, which is Saturday when the convention starts on a Wednesday: B11); anyone else on
        // the days of their entrance, all five with partout
        private bool IsAttending(DateOnly day)
        {
            if (context.ConventionStart is not { } start)
            {
                return true;
            }

            var number = day.DayNumber - start.DayNumber + 1;
            if (number is < 1 or > PluginDays)
            {
                return false;
            }
            if (IsJunior)
            {
                if (day.DayOfWeek == DayOfWeek.Saturday)
                {
                    return true;
                }
                if (!IsTicked(JuniorPlus))
                {
                    return false;
                }
            }

            return IsTicked("entry:partout") || IsTicked($"entry:{number}");
        }

        // check_overlap: the other run neither ends before this one starts nor starts after it ends
        private static bool Overlaps(RunOption run, RunOption other) =>
            run.Windows.Any(window => other.Windows.Any(otherWindow =>
                ActivitySignupRules.Overlaps(window.StartsAt, window.EndsAt, otherWindow.StartsAt, otherWindow.EndsAt)));

        // check_gm: an activity for both languages, the participant's main language, or a ticked activity language
        private bool SpeaksGameMasterLanguage(RunOption run)
        {
            var mainLanguage = values.GetValueOrDefault("main_lang");
            return run.GameMasterLanguage switch
            {
                ActivityLanguage.Danish => mainLanguage == "da" || IsTicked("activity_language:dansk"),
                ActivityLanguage.English => mainLanguage == "en" || IsTicked("activity_language:engelsk"),
                _ => true,
            };
        }

        private static JsonObject ActivityError(string type, RunOption run, string key) =>
            new()
            {
                ["type"] = type,
                ["id"] = key,
                ["activity"] = run.ActivityId,
                ["module"] = "activities",
            };

        // note:<name>: the previous system kept the notes as keys of a JSON column; Fastasys has a column for each of them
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

            if (WearCategory is not { } category)
            {
                AddError(pageKey, new JsonObject { ["type"] = "no_user_category", ["info"] = "wear_orders" });
                return 0;
            }

            outcome.Plan.ReplacesWearOrders = true;
            var total = 0m;
            foreach (var orderNode in orders)
            {
                total += orderNode is JsonObject order && order.ContainsKey("id")
                    ? ApplyIssuedWearOrder(pageKey, order, entries)
                    : ApplyWearOrder(pageKey, orderNode, category, entries);
            }
            foreach (var issued in participant.WearOrders.Where(order => order.IsReceived && !retainedIssuedWear.Contains(order.Id)))
                AddIssuedWearError(pageKey, issued.Id);

            // Issued historical items may exceed today's limit, but must never be silently removed.
            // Additional unissued choices still count against the normal total cap.
            foreach (var (wearId, amount) in orderedWear)
            {
                var max = context.Wear.GetValueOrDefault(wearId)?.MaxOrder ?? 0;
                var issuedAmount = participant.WearOrders.Where(order => order.IsReceived && order.WearPrice.WearTypeId == wearId).Sum(order => order.Amount);
                if (max > 0 && amount > max && amount > issuedAmount)
                {
                    AddError(
                        pageKey,
                        new JsonObject
                        {
                            ["type"] = "wear_order_range",
                            ["amount"] = amount,
                            ["max_order"] = max,
                            ["wear_id"] = wearId,
                            ["module"] = "wear",
                        }
                    );
                }
            }
            return total;
        }

        private void AddIssuedWearError(string pageKey, int? id)
        {
            if (outcome.Errors[pageKey] is JsonArray errors && errors.OfType<JsonObject>().Any(error => TextOf(error["type"]) == "wear_received")) return;
            AddError(pageKey, new JsonObject { ["type"] = "wear_received", ["module"] = "wear", ["order_id"] = id });
        }

        private decimal ApplyIssuedWearOrder(string pageKey, JsonObject requested, JsonArray entries)
        {
            var id = IntOf(requested["id"]);
            var existing = participant.WearOrders.FirstOrDefault(row => row.Id == id && row.IsReceived);
            if (existing is null || IntOf(requested["wear_id"]) != existing.WearPrice.WearTypeId
                || IntOf(requested["amount"]) != existing.Amount
                || AttributeIdsOf(requested["attributes"]) is not { } ids
                || !ids.Order().SequenceEqual(existing.Attributes.Select(attribute => attribute.AttributeId).Order())
                || (requested.ContainsKey("price") && IntOf(requested["price"]) != existing.WearPrice.Price)
                || (requested.ContainsKey("price_category") && IntOf(requested["price_category"]) != existing.WearPrice.ParticipantCategoryId)
                || !retainedIssuedWear.Add(existing.Id))
            {
                AddIssuedWearError(pageKey, id);
                return 0;
            }
            var line = ExistingWearLine(existing);
            entries.Add(line);
            return (decimal)existing.WearPrice.Price * existing.Amount;
        }

        // The existing price/category/attributes come only from the participant's authoritative row.
        // Do not reprice or revalidate an issued historical item against today's catalogue.
        private JsonObject ExistingWearLine(ParticipantWearOrder existing)
        {
            var wearId = existing.WearPrice.WearTypeId;
            orderedWear[wearId] = orderedWear.GetValueOrDefault(wearId) + existing.Amount;
            outcome.Plan.WearOrders.Add(new PlannedWearOrder(existing.WearPriceId, existing.Amount,
                existing.Attributes.Select(attribute => attribute.AttributeId).ToArray(), existing.IsReceived ? existing.Id : null));
            var attributes = new JsonArray(existing.Attributes.OrderBy(attribute => attribute.AttributeId)
                .Select(attribute => (JsonNode)JsonValue.Create(attribute.AttributeId)!).ToArray());
            return new JsonObject
            {
                ["special_module"] = "wear",
                ["key"] = "wear_orders",
                ["wear_id"] = wearId,
                ["amount"] = existing.Amount,
                ["attributes"] = attributes,
                ["single_price"] = existing.WearPrice.Price,
                ["price"] = (decimal)existing.WearPrice.Price * existing.Amount,
                ["is_received"] = existing.IsReceived,
                ["order_id"] = existing.Id,
                ["name"] = new JsonObject { ["da"] = existing.WearPrice.WearType.NameDanish, ["en"] = existing.WearPrice.WearType.NameEnglish },
            };
        }

        private void RetainWearWhenUnavailable()
        {
            if (outcome.Plan.ReplacesWearOrders || participant.WearOrders.Count == 0) return;
            var openPage = context.Pages.FirstOrDefault(page => IsPageOpen(page.Key, page.Value)
                && page.Value.Sections?.Any(section => section.Module == "wear" && IsSectionOpen(section)) == true).Key;
            // An omitted visible order list is not permission to remove issued items. A closed/hidden
            // wear section cannot submit at all, so retain every existing line and its canonical charge.
            if (openPage is not null)
                foreach (var issued in participant.WearOrders.Where(order => order.IsReceived))
                    AddIssuedWearError(openPage, issued.Id);
            foreach (var existing in participant.WearOrders.OrderBy(order => order.Id))
                AddLine(PageWithModule("wear") ?? "wear", ExistingWearLine(existing), (decimal)existing.WearPrice.Price * existing.Amount, first: false);
        }

        // The category from this signup, or the participant's own when it edits without changing it
        private int? WearCategory => categoryId ?? (participant.Id != 0 ? participant.CategoryId : null);

        // B16: the price for the participant's category, else the regular participant's
        private static WearPriceOption? WearPrice(WearOption wear, int category) =>
            wear.PricesByCategory.GetValueOrDefault(category)
            ?? wear.PricesByCategory.GetValueOrDefault(ParticipantCategory.ParticipantId);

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

            if (WearPrice(wear, category) is not { } price)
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
            orderedWear[wear.Id] = orderedWear.GetValueOrDefault(wear.Id) + amount.Value;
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

        // --- The form's checks after all pages (9c, logic.js check_page) ---

        // The plugin checks every open page before the signup is sent, also one with nothing to send; a page that wasn't
        // sent is checked as empty
        private void CheckForm()
        {
            foreach (var (pageKey, page) in PagesInOrder())
            {
                if (!IsPageOpen(pageKey, page))
                {
                    continue;
                }

                var sent = signup[pageKey] as JsonObject;
                var lookup = Lookup(pageKey, page);
                foreach (var section in page.Sections ?? [])
                {
                    CheckModule(pageKey, section);
                    CheckRequireOne(pageKey, section);

                    // A section that isn't "normal" disables its inputs, and the plugin skips disabled inputs
                    if (!IsSectionOpen(section))
                    {
                        continue;
                    }
                    foreach (var item in section.Items ?? [])
                    {
                        if (
                            item.FieldKey is { } id
                            && lookup.TryGetValue(id, out var entry)
                            && !entry.Disabled
                            && !entry.NoSubmit
                            && !IsItemClosed(item)
                        )
                        {
                            CheckItem(pageKey, item, sent?[id]);
                        }
                    }
                }
            }
        }

        // Required, digit-only text, equals and excludes. A no_submit item, such as the
        // e-mail confirmation that must equal the e-mail, isn't sent, so it can't be checked here.
        private void CheckItem(string pageKey, SignupItemDefinition item, JsonNode? value)
        {
            var id = item.FieldKey!;
            var isCheckbox = item.Type == "checkbox";
            var text = TextOf(value);

            // required_if's rules start from false; a value that isn't a text already has its own error
            var required =
                item.Required
                || (
                    Advanced(item.Advanced, "required_if") is { } rules
                    && SignupDisplayLogic.Evaluate(rules, JsValue.False, this).IsTruthy
                );
            if (required && (value == null || text != null) && (isCheckbox ? text != "on" : string.IsNullOrEmpty(text)))
            {
                AddError(
                    pageKey,
                    new JsonObject
                    {
                        ["type"] = "required",
                        ["info"] = $"{pageKey} {id}",
                        ["id"] = id,
                    }
                );
            }

            // This Fastasys field rule does not coerce the text: leading zeroes stay intact.
            if (item.Type == "text_input"
                && IsTrue(item.Advanced, "digits_only")
                && !string.IsNullOrEmpty(text)
                && text.Any(character => !char.IsAsciiDigit(character)))
            {
                AddError(pageKey, new JsonObject { ["type"] = "digits_only", ["id"] = id });
            }

            if (
                Advanced(item.Advanced, "equals") is { ValueKind: JsonValueKind.String } other
                && !JsValue.LooseEquals(ValueOf(id), ValueOf(other.GetString()!))
            )
            {
                AddError(pageKey, new JsonObject { ["type"] = "match", ["id"] = id });
            }

            if (Advanced(item.Advanced, "excludes") is not { } excludes)
            {
                return;
            }
            if (!isCheckbox)
            {
                AddError(
                    pageKey,
                    new JsonObject
                    {
                        ["type"] = "exclude_unsupported_type",
                        ["id"] = id,
                        ["input_type"] = item.Type,
                    }
                );
                return;
            }
            if (text != "on")
            {
                return;
            }
            foreach (var excluded in Ids(excludes))
            {
                if (!formItems.TryGetValue(excluded, out var otherItem) || otherItem.Item.Type != "checkbox")
                {
                    AddError(
                        pageKey,
                        new JsonObject
                        {
                            ["type"] = "exclude_unsupported_other_type",
                            ["id"] = id,
                            ["other_id"] = excluded,
                        }
                    );
                }
                else if (IsTicked(excluded))
                {
                    AddError(
                        pageKey,
                        new JsonObject
                        {
                            ["type"] = "excludes",
                            ["id"] = id,
                            ["other"] = excluded,
                        }
                    );
                }
            }
        }

        // require_one, or require_one_if's rules (from false) with its list: one of the inputs must be ticked or
        // filled. The plugin checks it whatever the section's status.
        private void CheckRequireOne(string pageKey, SignupSectionDefinition section)
        {
            var ids = Advanced(section.Advanced, "require_one");
            if (
                ids == null
                && Advanced(section.Advanced, "require_one_if") is { ValueKind: JsonValueKind.Object } conditional
                && conditional.TryGetProperty("rules", out var rules)
                && SignupDisplayLogic.Evaluate(rules, JsValue.False, this).IsTruthy
                && conditional.TryGetProperty("required", out var required)
            )
            {
                ids = required;
            }
            if (ids == null || Ids(ids.Value).Any(IsFilled))
            {
                return;
            }

            var error = new JsonObject { ["type"] = "require_one" };
            if (Advanced(section.Advanced, "section_id") is { ValueKind: JsonValueKind.String } sectionId)
            {
                error["id"] = sectionId.GetString();
            }
            error["section"] = true;
            AddError(pageKey, error);
        }

        // A checkbox is ticked, any other input not empty; an input the form doesn't have counts as filled
        private bool IsFilled(string id) =>
            formItems.TryGetValue(id, out var item) && item.Item.Type == "checkbox"
                ? IsTicked(id)
                : !ValueOf(id).Is(string.Empty);

        // The modules' check_errors
        private void CheckModule(string pageKey, SignupSectionDefinition section)
        {
            switch (section.Module)
            {
                // FVSignupModuleHero: unless its section is hidden, at least min_select cells
                case "hero":
                    if (
                        context.Hero is { } grid
                        && !Status(section.Advanced).Is(SignupDisplayLogic.Hidden)
                        && heroCells < grid.MinimumSelected
                    )
                    {
                        AddError(pageKey, new JsonObject { ["type"] = "min_selection", ["module"] = "hero" });
                    }
                    break;
                case "activities":
                    CheckAssignedJuniorGroups(pageKey);
                    CheckJuniorActivities(pageKey);
                    CheckDuties(pageKey);
                    CheckTimeExclusiveRuns(pageKey);
                    break;
                case "wear":
                    if (IsSectionOpen(section)) CheckRequiredWear(pageKey);
                    break;
            }
        }

        // A staff-allocated group has an actual physical seat. Participant edits can change
        // priority, but cannot remove its wish or change its role without staff coordination.
        private void CheckAssignedJuniorGroups(string pageKey)
        {
            if (!outcome.Plan.ReplacesWishes) return;
            foreach (var group in context.JuniorGroups.Values.Where(group => group.OwnAssigned))
            {
                var key = $"activity-group:{group.Id}";
                if (!int.TryParse(context.PreviousValues.GetValueOrDefault(key), NumberStyles.None,
                    CultureInfo.InvariantCulture, out var previous)) continue;
                var roles = outcome.Plan.JuniorGroupWishes.Where(wish => wish.GroupId == group.Id)
                    .Select(wish => wish.Role).ToHashSet();
                var hadPlayer = previous <= context.ChoiceCount || previous == context.ChoiceCount + 2;
                var hadGameMaster = previous > context.ChoiceCount;
                if (roles.Contains(RunSeatRole.Player) != hadPlayer || roles.Contains(RunSeatRole.GameMaster) != hadGameMaster)
                    AddError(pageKey, new JsonObject { ["type"] = "junior_group_assigned", ["id"] = key, ["module"] = "activities" });
            }
        }

        // check_junior: a junior wishes at least junior_min junior activities
        private void CheckJuniorActivities(string pageKey)
        {
            if (!IsJunior)
            {
                return;
            }

            var accepted = acceptedWishes.Count(wish => wish.Run.Type == ActivityType.Junior);
            if (accepted < context.JuniorMinimum)
            {
                AddError(
                    pageKey,
                    new JsonObject
                    {
                        ["type"] = "missing_junior",
                        ["module"] = "activities",
                        ["minimum"] = context.JuniorMinimum,
                        ["accepted"] = accepted,
                    }
                );
            }
        }

        // check_duties: whoever ticks game master or rules guide on the together page wishes to run a game (a board
        // game for a rules guide). B17: only wishes the participant could pick count (the plugin also counted hidden
        // ones).
        private void CheckDuties(string pageKey)
        {
            var needsGameMaster = IsTicked(GameMasterDuty);
            var needsRulesGuide = IsTicked(RulesGuideDuty);
            foreach (var (_, run, choice, _) in acceptedWishes)
            {
                if (choice <= context.ChoiceCount || run.GameMastersPerTeam <= 0)
                {
                    continue;
                }
                if (run.Type == ActivityType.BoardGame)
                {
                    needsRulesGuide = false;
                }
                else
                {
                    needsGameMaster = false;
                }
            }

            if (needsGameMaster)
            {
                AddError(pageKey, MissingTask(GameMasterDuty, "gm"));
            }
            if (needsRulesGuide)
            {
                AddError(pageKey, MissingTask(RulesGuideDuty, "rules"));
            }
        }

        private static JsonObject MissingTask(string id, string category) =>
            new()
            {
                ["type"] = "missing_task",
                ["id"] = id,
                ["category"] = category,
                ["module"] = "activities",
            };

        // choice_click: on one day, two overlapping time-exclusive runs can't both be 1st priority (game master and 1st
        // counts as 1st), nor both 2nd
        private void CheckTimeExclusiveRuns(string pageKey)
        {
            for (var i = 0; i < acceptedWishes.Count; i++)
            {
                var (key, run, choice, groupId) = acceptedWishes[i];
                var priority = ExclusivePriority(choice);
                if (groupId != null || !run.IsTimeExclusive || priority == 0)
                {
                    continue;
                }

                for (var j = 0; j < i; j++)
                {
                    var (otherKey, other, otherChoice, otherGroupId) = acceptedWishes[j];
                    if (
                        otherGroupId == null && other.IsTimeExclusive
                        && (other.Day == run.Day || run.AdditionalBlocks is { Count: > 0 } || other.AdditionalBlocks is { Count: > 0 })
                        && ExclusivePriority(otherChoice) == priority
                        && Overlaps(run, other)
                    )
                    {
                        var error = ActivityError("exclusive_overlap", run, key);
                        error["other"] = otherKey;
                        AddError(pageKey, error);
                        break;
                    }
                }
            }
        }

        private int ExclusivePriority(int choice) =>
            choice == 1 || choice == context.ChoiceCount + 2 ? 1
            : choice == 2 ? 2
            : 0;

        // FVSignupModuleWear.check_errors: a required wear type with a price for the participant must be ordered
        private void CheckRequiredWear(string pageKey)
        {
            if (WearCategory is not { } category)
            {
                return;
            }

            foreach (var wear in context.Wear.Values.OrderBy(wear => wear.Id))
            {
                if (wear.IsRequired && WearPrice(wear, category) != null && !orderedWear.ContainsKey(wear.Id))
                {
                    AddError(
                        pageKey,
                        new JsonObject
                        {
                            ["type"] = "required_wear",
                            ["module"] = "wear",
                            ["wear_id"] = wear.Id,
                        }
                    );
                }
            }
        }

        // --- After all pages ---

        private void Finish()
        {
            // Agreed 2026-12-07: an edit keeps what the form can't send now (a page or item closed in the late signup, or
            // ticked Deaktiveret): the languages and sleeping areas ticked before, and tickets (KeepTickets). The previous system
            // replaced them all on every signup.
            languages.AddRange(KeptTicks("activity_language:", Languages).Where(kept => !languages.Contains(kept)));
            if (!RemovesOrdinaryTickets || !CanRemoveOrdinaryTickets)
                sleepingAreas.AddRange(
                    KeptTicks("sleeping_area:", SleepingAreaValues.Options).Where(kept => !sleepingAreas.Contains(kept))
                );
            participant.ActivityLanguages = [.. languages.Order()];
            participant.SleepingAreas = [.. sleepingAreas];
            KeepTickets();
            var plannedTickets = context.Tickets.Concat(context.OwnTickets).DistinctBy(ticket => ticket.Id)
                .Where(ticket => outcome.Plan.TicketTypeIds.Contains(ticket.Id) || outcome.Plan.KeptTicketTypeIds.Contains(ticket.Id))
                .ToArray();
            if (IsJunior && plannedTickets.Count(ticket => ticket.Kind is TicketKind.Junior or TicketKind.JuniorReserve) != 1)
                AddError("junior", new JsonObject { ["type"] = "required", ["id"] = "junior:entrance" });
            // Existing staff-issued tickets remain retained by the historical KeepTickets policy.
            // ApplyJunior rejects any new Junior purchase by a non-Junior; admission classification still validates confirmation.
            if (IsJunior && context.IsJuniorOpen && !context.IsLate)
            {
                var ordinary = plannedTickets;
                if (IsTicked(JuniorPlus) && !ordinary.Any(ticket => ticket.Kind == TicketKind.Entrance))
                    AddError("entry", new JsonObject { ["type"] = "required", ["id"] = "entry:partout" });
                if (IsTicked(JuniorPlus) && ordinary.Any(ticket => ticket.Kind == TicketKind.Mattress
                    || (ticket.Kind == TicketKind.Sleeping && (!ticket.IsFastaFamily || ticket.AgeGroup != TicketAgeGroup.Child))))
                    AddError("entry", new JsonObject { ["type"] = "family_sleeping_required", ["id"] = "sleeping:partout" });
                var ownOrdinary = context.OwnTickets.Where(IsOrdinaryAdmissionOrLodging).ToArray();
                // A missing designer rule must not bypass the reduction fence simply by leaving the entry page open.
                var removingOrdinary = ownOrdinary.Any(own => ordinary.All(ticket => ticket.Id != own.Id));
                var blockedReduction = removingOrdinary && !CanRemoveOrdinaryTickets;
                var blockedJuniorOnly = !IsTicked(JuniorPlus)
                    && (ordinary.Any(IsOrdinaryAdmissionOrLodging)
                        || participant.Foods.Count > 0 || context.RetainedFoods.Count > 0
                        || (ownOrdinary.Length > 0 && (!ExplicitJuniorOnly || !CanRemoveOrdinaryTickets)));
                if (IsTicked(JuniorPlus) && removingOrdinary && !blockedReduction)
                    foreach (var removed in ownOrdinary.Where(own => ordinary.All(ticket => ticket.Id != own.Id)))
                        AddLine("junior", new JsonObject { ["key"] = "junior_removed_ticket", ["value"] = removed.Name, ["price"] = 0 }, 0, first: false);
                if (blockedReduction || blockedJuniorOnly)
                    AddError("junior", new JsonObject { ["type"] = "junior_transition_staff", ["id"] = JuniorPlus });
            }
            for (var index = 0; index < context.RetainedFoods.Count; index++)
            {
                var food = context.RetainedFoods[index];
                var order = food.Order;
                outcome.Plan.Foods.Add(new PlannedFood(order.FoodTypeId, DateOnly.FromDateTime(order.Date)));
                AddLine("food", new JsonObject
                {
                    ["key"] = "staff_food",
                    ["value"] = new JsonObject { ["da"] = food.NameDanish, ["en"] = food.NameEnglish },
                    ["date"] = order.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ["amount"] = order.Quantity,
                    ["price"] = retainedFoodPrices[index],
                }, retainedFoodPrices[index], first: false);
            }
            outcome.Plan.ReplacesHeroAvailability = context.Pages.Any(page =>
                !hiddenPages.Contains(page.Key) && page.Value.Sections?.Any(section => section.Module == "hero") == true
            );

            // An organizer must pick an area. The area still marks authors and designers;
            // editing signup must not overwrite an existing staff/historical own-game link.
            if (IsOrganizer && participant.OrganizerAreaId == null)
            {
                AddError("organizer", new JsonObject { ["type"] = "no_organizer_selection", ["id"] = "participant" });
            }
            else if (participant.OrganizerAreaId is OrganizerAreaIds.ScenarioAuthorId or OrganizerAreaIds.BoardGameDesignerId)
            {
                participant.IsAuthorOrDesigner = true;
            }
            else
            {
                participant.IsAuthorOrDesigner = false;
            }

            if (juniorContact.Length > 0)
            {
                participant.JuniorContact = juniorContact;
            }

            // B9: the GDPR consent must be given wherever the form asks for it (the previous system only checked that it was sent);
            // once, when the form's own required check hasn't said so already
            if (
                !outcome.Plan.GdprAccepted
                && PageWithItem("gdpr_accept") is { } gdprPage
                && !HasError("required", "gdpr_accept")
            )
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

        // The values of the checkboxes <prefix><value> that were ticked before and can't be read now
        private IEnumerable<T> KeptTicks<T>(string prefix, IReadOnlyDictionary<string, T> byValue) =>
            context
                .PreviouslyTicked.Where(key =>
                    key.StartsWith(prefix, StringComparison.Ordinal)
                    && PageWithItem(key) == null
                    && byValue.ContainsKey(key[prefix.Length..])
                )
                .Order(StringComparer.Ordinal)
                .Select(key => byValue[key[prefix.Length..]]);

        // The participant's tickets the signup doesn't give but an edit keeps (agreed 2026-12-07): staff-given types, the
        // bank transfer fee (the previous system kept its id 37), types no tick buys, and types whose tick can't be read now (a page
        // or item closed in the late signup, or ticked Deaktiveret). The previous system kept only the fee and, in the late signup,
        // the sparkling wine (its id 81); it dropped a junior's junior ticket in the late signup (B4).
        private void KeepTickets()
        {
            foreach (var own in context.OwnTickets.OrderBy(own => own.Id))
            {
                // Explicit, eligible Junior-only conversion is not a generally hidden-page edit.
                // Remove only ordinary signup-owned tickets after finance and fulfillment checks.
                if (RemovesOrdinaryTickets && CanRemoveOrdinaryTickets && IsOrdinaryAdmissionOrLodging(own))
                {
                    AddLine("junior", new JsonObject { ["key"] = "junior_removed_ticket", ["value"] = own.Name, ["price"] = 0 }, 0, first: false);
                    continue;
                }
                var key = BuyingKey(own, context.ConventionStart);
                var kept =
                    !own.IsOfferedInSignup
                    || own.Kind == TicketKind.BankFee
                    || key == null
                    || PageWithItem(key) == null;
                if (
                    kept
                    && !outcome.Plan.TicketTypeIds.Contains(own.Id)
                    && !outcome.Plan.KeptTicketTypeIds.Contains(own.Id)
                )
                {
                    outcome.Plan.KeptTicketTypeIds.Add(own.Id);
                    if (!own.IsOfferedInSignup)
                    {
                        AddStaffTicketLine(own, key);
                    }
                }
            }
        }

        // A kept staff-given ticket is in the breakdown and the total (the user, 2026-12-07), last on the page of its tick,
        // or the entry page when it has none: {key: staff_ticket, value: its name, id, price}
        private void AddStaffTicketLine(TicketOption ticket, string? key)
        {
            var page = (key == null ? null : context.Pages.Keys.Order(StringComparer.Ordinal).FirstOrDefault(HasItem))
                ?? "entry";
            AddLine(
                page,
                new JsonObject
                {
                    ["key"] = "staff_ticket",
                    ["value"] = ticket.Name,
                    ["id"] = ticket.Id,
                    ["price"] = ticket.Price,
                },
                ticket.Price,
                first: false
            );

            bool HasItem(string pageKey) => Lookup(pageKey, context.Pages[pageKey]).ContainsKey(key!);
        }

        private string? PageWithItem(string fieldKey) =>
            context
                .Pages.Where(page =>
                    !hiddenPages.Contains(page.Key)
                    && Lookup(page.Key, page.Value).TryGetValue(fieldKey, out var entry)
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
            // During the late signup, main's main_signup_only.items[page] are disabled (the previous system getPage's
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
                    if (item.FieldKey is not { } id)
                        continue;
                    lookup[id] = new LookupEntry(
                        section,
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
        ) => lookup.ContainsKey(key) || page.Sections?.Any(section => IsModuleKey(section.Module, key)) == true;

        // A key the module sends
        private static bool IsModuleKey(string? module, string key) =>
            module switch
            {
                "activities" => key.StartsWith("activity:", StringComparison.Ordinal)
                    || key.StartsWith("activity-group:", StringComparison.Ordinal),
                "food" => key.StartsWith("food:", StringComparison.Ordinal),
                "hero" => key.StartsWith("hero:", StringComparison.Ordinal),
                "pronouns" => key == "pronouns",
                "wear" => key == "wear_orders",
                _ => false,
            };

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

        private bool HasError(string type, string id) =>
            outcome.Errors.Any(page =>
                page.Value is JsonArray errors
                && errors.Any(error => TextOf(error?["type"]) == type && TextOf(error?["id"]) == id)
            );

        // A group:item key the engine doesn't know; the previous system's info is "group item" (split at the first colon)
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

    /// <summary>
    /// The signup's tick for a ticket type and its value (the previous system loadSignup): entry:partout or entry:&lt;day&gt; for an
    /// entrance (day 1 is the convention's first day), sleeping:… for a night's sleep, junior:entrance, the misc
    /// checkboxes, and the amount of misc:extra_support / misc:secret_support. None for a parent's ticket (the
    /// participant category buys it), the bank transfer fee and other types, or a day ticket without the convention's
    /// start or before it.
    /// </summary>
    public static (string Key, string Value)? TickOf(TicketOption ticket, DateOnly? conventionStart)
    {
        switch (ticket.Kind)
        {
            case TicketKind.Entrance:
            case TicketKind.Sleeping:
                var group = ticket.Kind == TicketKind.Entrance ? "entry" : "sleeping";
                if (ticket.IsAllConvention)
                {
                    return ($"{group}:partout", "on");
                }
                if (conventionStart is not { } start || ticket.Day < start)
                {
                    return null;
                }
                return ($"{group}:{ticket.Day.DayNumber - start.DayNumber + 1}", "on");
            case TicketKind.Junior:
            case TicketKind.JuniorReserve:
                return ("junior:entrance", "on");
            case TicketKind.AleaMembership:
                return ("misc:alea", "on");
            case TicketKind.TicketFee:
                return ("misc:ticket_fee", "on");
            case TicketKind.Mattress:
                return ("misc:mattres", "on");
            case TicketKind.Bus:
                return ("misc:fastaval_bus", "on");
            case TicketKind.Party:
                return ("misc:party1", "on");
            case TicketKind.RichUncle:
                return ("misc:extra_support", ticket.Price.ToString(CultureInfo.InvariantCulture));
            case TicketKind.SecretUncle:
                return ("misc:secret_support", ticket.Price.ToString(CultureInfo.InvariantCulture));
            default:
                return null;
        }
    }

    // The key whose value buys a ticket type: its tick, or the participant category for a parent's ticket
    public static string? BuyingKey(TicketOption ticket, DateOnly? conventionStart) =>
        ticket.Kind == TicketKind.Parent ? "participant" : TickOf(ticket, conventionStart)?.Key;

    // The checkboxes activity_language:<value> and sleeping_area:<value> by their participant values
    public static string LanguageValue(ParticipantLanguage language) =>
        Languages.Single(entry => entry.Value == language).Key;

    public static string SleepingAreaValue(SleepingArea area) => SleepingAreaValues.KeyOf(area);

    public static string HeroPeriodValue(HeroPeriod period) => HeroPeriods.Single(entry => entry.Value == period).Key;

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

    // A key the editor keeps in "Avanceret" (display_logic, required_if, excludes …)
    private static JsonElement? Advanced(Dictionary<string, JsonElement>? advanced, string name) =>
        advanced != null && advanced.TryGetValue(name, out var value) ? value : null;

    private static string? Text(JsonElement value, string name) =>
        value.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    // A list of infosys_ids, or one (the editor allows a text for excludes; the plugin would read its letters)
    private static IEnumerable<string> Ids(JsonElement ids) =>
        ids.ValueKind switch
        {
            JsonValueKind.Array => ids.EnumerateArray()
                .Where(id => id.ValueKind == JsonValueKind.String)
                .Select(id => id.GetString()!),
            JsonValueKind.String => [ids.GetString()!],
            _ => [],
        };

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
