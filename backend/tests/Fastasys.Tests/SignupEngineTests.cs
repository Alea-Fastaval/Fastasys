using Fastasys.ApiService.Modules.Signup.Evaluation;
using Fastasys.ApiService.Modules.Signup.Forms;
using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Wear.Contracts;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Services;
using static Fastasys.ApiService.Modules.Signup.Evaluation.SignupEngine;

namespace Fastasys.Tests;

// Pins the signup's dry run (the previous system SignupApiModel::applySignup), ported on 2026-12-06 as step 9b, with the fixes
// agreed on 2026-11-24 and 2026-12-06 (B2, B3, B5–B11, B16, the parent line, required pronouns).
public class SignupEngineTests
{
    // Fastaval 2027: Wednesday 24 to Monday 29 March
    private static readonly DateOnly Start = new(2027, 3, 24);

    private const string Adult = "1990-05-01";

    // 10 at the convention's start
    private const string Child = "2017-01-01";

    // 17 and 18 at the convention's start
    private const string Seventeen = "2009-12-01";
    private const string Eighteen = "2009-03-24";

    // advanced: the item's "Avanceret" keys as JSON (display_logic, equals, excludes …)
    private static SignupItemDefinition Item(
        string id,
        bool required = false,
        bool disabled = false,
        string[]? options = null,
        bool noSubmit = false,
        string type = "text_input",
        string? advanced = null
    )
    {
        var rules = advanced == null ? null : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(advanced);
        if (noSubmit)
        {
            rules ??= [];
            rules["no_submit"] = JsonSerializer.SerializeToElement(true);
        }

        return new()
        {
            Type = type,
            FieldKey = id,
            Required = required,
            Disabled = disabled,
            Options = options?.Select(value => new SignupOptionDefinition { Value = value }).ToList(),
            Advanced = rules,
        };
    }

    private static SignupItemDefinition[] Items(params string[] ids) => [.. ids.Select(id => Item(id))];

    private static SignupPageDefinition Page(string? module, params SignupItemDefinition[] items) =>
        new()
        {
            Sections =
                module == null
                    ? [new SignupSectionDefinition { Items = items }]
                    : [new SignupSectionDefinition { Items = items }, new SignupSectionDefinition { Module = module }],
        };

    private static readonly Dictionary<string, SignupPageDefinition> Pages = new()
    {
        ["practical"] = Page(
            "pronouns",
            Item("participant", required: true),
            Item("fornavn", required: true),
            Item("efternavn"),
            Item("email"),
            Item("mobiltlf"),
            Item("nickname"),
            Item("country"),
            Item("birthdate"),
            Item("main_lang"),
            Item("medbringer_mobil"),
            Item("gdpr_accept"),
            Item("knows_fastaval_from", options: ["", "1", "2"]),
            Item("work_area"),
            Item("financial_struggle"),
            Item("desired_activities"),
            Item("gm_max"),
            Item("favourite_colour"),
            Item("info_text", required: true, noSubmit: true),
            Item("old_field", required: true, disabled: true)
        ),
        ["entry"] = Page(
            null,
            Items(
                "entry:partout",
                "entry:1",
                "entry:2",
                "entry:9",
                "sleeping:partout",
                "sleeping:1",
                "sleeping_area:family",
                "sleeping_area:regular",
                "sleeping_area:attic",
                "misc:mattres",
                "misc:party1",
                "misc:alea",
                "misc:ticket_fee",
                "misc:fastaval_bus",
                "misc:extra_support",
                "misc:secret_support",
                "misc:pony",
                "note:sleeping"
            )
        ),
        ["activity"] = Page(
            "activities",
            Items("activity_language:dansk", "activity_language:engelsk", "activity_language:klingon")
        ),
        ["food"] = Page("food"),
        ["wear"] = Page("wear"),
        ["hero"] = Page("hero", Items("note:gds", "supergds")),
        ["junior"] = Page(
            null,
            Items(
                "junior:entrance",
                "junior:plus",
                "junior:contact_name",
                "junior:contact_number",
                "junior:contact_mail",
                "note:junior_comment"
            )
        ),
        ["extra"] = Page(null, Item("ready_mandag"), Item("supergm", disabled: true), Item("note:comment")),
    };

    private const string MainConfig = """
        {
          "age_kid": 15,
          "age_young": 21,
          "max_junior_tickets": 2, "max_junior_reserve": 10,
          "main_signup_only": { "pages": ["activity"], "items": { "extra": ["ready_mandag"] } }
        }
        """;

    private static TicketOption Ticket(
        int id,
        int price,
        TicketKind kind,
        bool partout = true,
        int day = 1,
        TicketAgeGroup group = TicketAgeGroup.All,
        bool alea = false,
        bool organizer = false,
        bool family = false
    ) => new(id, price, Start.AddDays(day - 1), kind, partout, group, alea, organizer, family);

    private static readonly TicketOption[] Tickets =
    [
        Ticket(1, 400, TicketKind.Entrance),
        Ticket(2, 200, TicketKind.Entrance, group: TicketAgeGroup.Child),
        Ticket(3, 300, TicketKind.Entrance, alea: true),
        Ticket(4, 0, TicketKind.Entrance, organizer: true),
        Ticket(6, 120, TicketKind.Entrance, partout: false, day: 1),
        Ticket(7, 130, TicketKind.Entrance, partout: false, day: 2),
        Ticket(8, 150, TicketKind.Sleeping),
        Ticket(9, 0, TicketKind.Sleeping, organizer: true),
        Ticket(10, 100, TicketKind.Sleeping, family: true),
        Ticket(11, 50, TicketKind.Sleeping, partout: false, day: 1),
        Ticket(12, 200, TicketKind.Parent),
        Ticket(13, 100, TicketKind.Junior),
        Ticket(14, 110, TicketKind.JuniorReserve),
        Ticket(15, 50, TicketKind.Mattress),
        Ticket(16, 90, TicketKind.Party),
        Ticket(17, 50, TicketKind.AleaMembership),
        Ticket(18, 15, TicketKind.TicketFee),
        Ticket(19, 100, TicketKind.Bus),
        Ticket(20, 100, TicketKind.RichUncle),
        Ticket(21, 300, TicketKind.RichUncle),
        Ticket(22, 200, TicketKind.SecretUncle),
        Ticket(23, 1500, TicketKind.RichUncle),
    ];

    private static ServingOption Serving(int id, int day, params FoodOption[] types) =>
        new(id, Start.AddDays(day - 1), types.ToDictionary(type => type.FoodTypeId));

    private static readonly WearRules.Attribute SizeS = new(201, WearAttributeKind.Size, "S", 1);
    private static readonly WearRules.Attribute SizeM = new(202, WearAttributeKind.Size, "M", 2);
    private static readonly WearRules.Attribute Black = new(203, WearAttributeKind.Color, "Sort", 1);

    private static readonly Context BaseContext = new()
    {
        Pages = Pages,
        MainConfig = SignupFormJson.ParseConfig(MainConfig),
        ChoiceCount = 4,
        IsJuniorOpen = true,
        ConventionStart = Start,
        ConventionEnd = Start.AddDays(5),
        Today = new DateOnly(2027, 2, 15),
        Tickets = Tickets,
        CategoryIds = new HashSet<int> { 1, 2, 3, 4 },
        CountryCodes = new HashSet<string> { "DK", "SE" },
        OrganizerAreaIds = new HashSet<int> { 1, 2, 5 },
        Servings = new Dictionary<int, ServingOption>
        {
            [1] = Serving(1, 1, new FoodOption(101, 40m, MealPeriod.Breakfast)),
            [2] = Serving(
                2,
                1,
                new FoodOption(102, 60m, MealPeriod.Dinner),
                new FoodOption(103, 60m, MealPeriod.Dinner)
            ),
            [3] = Serving(3, 2, new FoodOption(104, 40m, MealPeriod.Breakfast)),
            [4] = Serving(4, 3, new FoodOption(106, 45m, MealPeriod.Breakfast)),
        },
        Wear = new Dictionary<int, WearOption>
        {
            [1] = new(
                1,
                0,
                new Dictionary<int, WearPriceOption> { [1] = new(11, 150), [2] = new(12, 0) },
                [new(1, SizeS), new(1, SizeM)],
                false
            ),
            [2] = new(2, 2, new Dictionary<int, WearPriceOption> { [2] = new(21, 100) }, [], false),
            [3] = new(3, 0, new Dictionary<int, WearPriceOption> { [1] = new(31, 80) }, [], false),
        },
        WearAttributes = new Dictionary<int, WearRules.Attribute>
        {
            [201] = SizeS,
            [202] = SizeM,
            [203] = Black,
        },
        Runs = new Dictionary<int, RunOption>
        {
            [1] = Run(1, 10),
            [2] = Run(2, 11, minAge: 18, gameMasters: 0, price: 0),
            [3] = Run(3, 12, full: true),
        },
    };

    // A run on convention day N (1 = Wednesday) from startHour for some hours; the times are UTC
    private static RunOption Run(
        int id,
        int activityId,
        int? minAge = null,
        int gameMasters = 1,
        int price = 30,
        bool full = false,
        ActivityType type = ActivityType.Scenario,
        bool canSignUp = true,
        bool exclusive = false,
        ActivityLanguage gameMasterLanguage = ActivityLanguage.DanishAndEnglish,
        int maxSignups = 0,
        int playersPerTeam = 5,
        int day = 2,
        int startHour = 10,
        int hours = 4
    )
    {
        var date = Start.AddDays(day - 1);
        var startsAt = date.ToDateTime(new TimeOnly(startHour, 0), DateTimeKind.Utc);
        return new(
            id,
            activityId,
            minAge,
            gameMasters,
            price,
            full,
            type,
            canSignUp,
            exclusive,
            gameMasterLanguage,
            maxSignups,
            playersPerTeam,
            date,
            startsAt,
            startsAt.AddHours(hours)
        );
    }

    // A signup without errors: the practical page with what is required
    private static JsonObject Valid(string category = "Deltager", string? birthDate = Adult)
    {
        var practical = new JsonObject
        {
            ["participant"] = category,
            ["fornavn"] = "Test",
            ["gdpr_accept"] = "on",
            ["pronouns"] = "fs",
        };
        if (birthDate != null)
        {
            practical["birthdate"] = birthDate;
        }
        if (category == "Arrangør")
        {
            practical["work_area"] = "5";
        }
        return new JsonObject { ["practical"] = practical };
    }

    private static JsonObject Valid(
        string page,
        JsonObject items,
        string category = "Deltager",
        string? birthDate = Adult
    )
    {
        var signup = Valid(category, birthDate);
        signup[page] = items;
        return signup;
    }

    private static (Outcome Outcome, Participant Participant) Apply(JsonObject signup, Context? context = null)
    {
        var participant = new Participant();
        return (SignupEngine.Apply(signup, context ?? BaseContext, participant), participant);
    }

    private static string[] Types(string? type) => type == null ? [] : [type];

    private static string[] ErrorTypes(Outcome outcome, string page) =>
        outcome.Errors[page] is JsonArray errors ? [.. errors.Select(error => (string)error!["type"]!)] : [];

    private static JsonObject Error(Outcome outcome, string page, string type) =>
        outcome.Errors[page]!.AsArray().Single(error => (string?)error!["type"] == type)!.AsObject();

    private static string[] LineKeys(Outcome outcome, string page) =>
        outcome.Categories[page] is JsonArray lines ? [.. lines.Select(line => (string?)line!["key"] ?? "")] : [];

    private static JsonObject Line(Outcome outcome, string page, string key) =>
        outcome.Categories[page]!.AsArray().Single(line => (string?)line!["key"] == key)!.AsObject();

    private static decimal Number(JsonNode? node) => decimal.Parse(node!.ToJsonString(), CultureInfo.InvariantCulture);

    private static void AssertJson(string expected, JsonNode? actual) =>
        Assert.Equal(JsonNode.Parse(expected)!.ToJsonString(), actual?.ToJsonString());

    // --- Pages and fields ---

    [Fact]
    public void AValidSignup_SetsTheFields_WithoutErrors()
    {
        var signup = Valid();
        var practical = signup["practical"]!.AsObject();
        practical["efternavn"] = "Testesen";
        practical["email"] = " test@example.invalid ";
        practical["mobiltlf"] = "+4512345678";
        practical["nickname"] = "Testy";
        practical["country"] = "DK";
        practical["main_lang"] = "en";
        practical["medbringer_mobil"] = "on";
        practical["knows_fastaval_from"] = "2";
        practical["desired_activities"] = "3";
        practical["gm_max"] = "";

        var (outcome, participant) = Apply(signup);

        Assert.False(outcome.HasErrors, outcome.Errors.ToJsonString());
        Assert.Equal(ParticipantCategory.ParticipantId, participant.CategoryId);
        Assert.Equal("Test", participant.FirstName);
        Assert.Equal("Testesen", participant.LastName);
        // The previous system normalized both on every save
        Assert.Equal("test@example.invalid", participant.Email);
        Assert.Equal("12345678", participant.PhoneNumber);
        Assert.Equal("Testy", participant.Nickname);
        Assert.Equal("DK", participant.CountryCode);
        Assert.Equal(new DateOnly(1990, 5, 1), participant.BirthDate);
        Assert.Equal(PreferredLanguage.English, participant.PreferredLanguage);
        Assert.True(participant.SmsSignup);
        Assert.Equal("fs", participant.Pronouns);
        Assert.Equal(3, participant.DesiredActivities);
        Assert.Null(participant.MaxGameMasterRuns);
        Assert.True(outcome.Plan.GdprAccepted);
        Assert.Equal(2, outcome.Plan.KnowsFastavalFrom);
        Assert.Equal(0, outcome.Total);
        // The breakdown has a line for each field in the order sent, but not the empty gm_max
        Assert.Equal(
            [
                "participant",
                "fornavn",
                "gdpr_accept",
                "pronouns",
                "birthdate",
                "efternavn",
                "email",
                "mobiltlf",
                "nickname",
                "country",
                "main_lang",
                "medbringer_mobil",
                "knows_fastaval_from",
                "desired_activities",
                "sub_total",
            ],
            LineKeys(outcome, "practical")
        );
        AssertJson(
            """{"special_module":"pronouns","key":"pronouns","value":"fs"}""",
            Line(outcome, "practical", "pronouns")
        );
    }

    [Fact]
    public void TheBreakdown_LeavesOutEmptyZeroAndUntickedFields()
    {
        // The previous system: if ($value === "" || $value == 0 || $value === "off") no line
        var signup = Valid();
        signup["practical"]!["efternavn"] = "";
        signup["practical"]!["desired_activities"] = "0";
        signup["practical"]!["medbringer_mobil"] = "off";

        var (outcome, participant) = Apply(signup);

        Assert.False(outcome.HasErrors);
        Assert.DoesNotContain("efternavn", LineKeys(outcome, "practical"));
        Assert.DoesNotContain("desired_activities", LineKeys(outcome, "practical"));
        Assert.DoesNotContain("medbringer_mobil", LineKeys(outcome, "practical"));
        Assert.False(participant.SmsSignup);
        Assert.Equal(0, participant.DesiredActivities);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARequiredItem_MustBeSent_NullIsNotSent(bool sendNull)
    {
        // The previous system: isset($signup[$page][$key]) for required items. Required items that are disabled or no_submit (a
        // text that sends nothing) aren't required.
        var signup = Valid();
        signup["practical"]!.AsObject().Remove("fornavn");
        if (sendNull)
        {
            signup["practical"]!["fornavn"] = null;
        }

        var (outcome, _) = Apply(signup);

        AssertJson("""[{"type":"required","info":"practical fornavn","id":"fornavn"}]""", outcome.Errors["practical"]);
    }

    [Theory]
    [InlineData("0042", true)]
    [InlineData("4a", false)]
    [InlineData("-42", false)]
    [InlineData("4 2", false)]
    [InlineData("٤٢", false)]
    public void DigitsOnlyRejectsNonAsciiDigitsWithoutCoercingText(string value, bool valid)
    {
        var original = Pages["practical"];
        var practical = original with
        {
            Sections =
            [
                original.Sections![0] with
                {
                    Items = original.Sections[0].Items!.Select(item => item.FieldKey == "fornavn"
                        ? Item("fornavn", required: true, advanced: """{"digits_only":true}""")
                        : item).ToArray(),
                },
                .. original.Sections.Skip(1),
            ],
        };
        var pages = new Dictionary<string, SignupPageDefinition>(Pages) { ["practical"] = practical };
        var signup = Valid();
        signup["practical"]!["fornavn"] = value;
        var (outcome, participant) = Apply(signup, BaseContext with { Pages = pages });
        if (valid)
        {
            Assert.False(outcome.HasErrors);
            Assert.Equal(value, participant.FirstName);
        }
        else
        {
            Assert.Equal(["digits_only"], ErrorTypes(outcome, "practical"));
            Assert.Equal("fornavn", (string?)Error(outcome, "practical", "digits_only")["id"]);
        }
    }

    [Fact]
    public void ADisabledItem_IsSkipped_WithAWarning()
    {
        var signup = Valid();
        signup["practical"]!["old_field"] = "x";
        signup["extra"] = new JsonObject { ["supergm"] = "on" };

        var (outcome, participant) = Apply(signup);

        Assert.False(outcome.HasErrors);
        Assert.False(participant.SuperGameMaster);
        AssertJson(
            """[{"special_module":"submit","warning":"input_disabled","id":"supergm"},{"key":"sub_total","value":0}]""",
            outcome.Categories["extra"]
        );
    }

    [Theory]
    [InlineData("favourite_colour")]
    [InlineData("info_text")]
    public void AnItemTheEngineDoesNotKnow_IsNoField(string key)
    {
        // Also an item that isn't submitted (no_submit, e.g. email-confirm or together:hero) when it is sent anyway:
        // The previous system's applySignup only skipped those when loading a signup
        var signup = Valid();
        signup["practical"]![key] = "blå";

        var (outcome, _) = Apply(signup);

        AssertJson($$"""[{"type":"no_field","info":"participant {{key}}"}]""", outcome.Errors["practical"]);
    }

    [Fact]
    public void AKey_IsOnlyReadOnItsOwnPage()
    {
        // Fixed: the previous system read any key on any page, so a page closed during the late signup could be filled through
        // another page
        var signup = Valid("entry", new JsonObject { ["email"] = "test@example.invalid", ["supergds"] = "on" });

        var (outcome, participant) = Apply(signup);

        Assert.Equal(["no_field", "no_field"], ErrorTypes(outcome, "entry"));
        Assert.Equal("entry email", (string?)outcome.Errors["entry"]![0]!["info"]);
        Assert.NotEqual("test@example.invalid", participant.Email);
        Assert.False(participant.SuperHero);
    }

    [Fact]
    public void AnUnknownPage_OrOneThatIsNotAnObject_IsAMissingPage()
    {
        var signup = Valid();
        signup["bonus"] = new JsonObject();
        signup["entry"] = "on";

        var (outcome, _) = Apply(signup);

        AssertJson("""[{"type":"missing_page","info":"bonus"}]""", outcome.Errors["bonus"]);
        Assert.Equal(["missing_page"], ErrorTypes(outcome, "entry"));
    }

    [Fact]
    public void AMainSignupOnlyPage_IsDisabled_DuringTheLateSignup()
    {
        // A stale or crafted selection must not silently disappear from the confirmed registration.
        var signup = Valid("activity", new JsonObject { ["activity:1"] = "1" });

        var (outcome, _) = Apply(signup, BaseContext with { IsLate = true });

        Assert.True(outcome.HasErrors);
        AssertJson("""[{"type":"late_selection_closed","info":"activity"}]""", outcome.Errors["activity"]);
        Assert.Empty(outcome.Plan.Wishes);
        Assert.False(outcome.Plan.ReplacesWishes);
    }

    [Fact]
    public void AMainSignupOnlyItem_IsDisabled_DuringTheLateSignup()
    {
        var signup = Valid("extra", new JsonObject { ["ready_mandag"] = "on" });

        var (late, lateParticipant) = Apply(signup, BaseContext with { IsLate = true });
        var (onTime, onTimeParticipant) = Apply(signup.DeepClone().AsObject());

        Assert.False(late.HasErrors);
        Assert.Equal("input_disabled", (string?)late.Categories["extra"]![0]!["warning"]);
        Assert.False(lateParticipant.SetupHelpMonday);
        Assert.True(onTimeParticipant.SetupHelpMonday);
        Assert.False(onTime.HasErrors);
    }

    [Fact]
    public void AdultCannotPurchaseJuniorAdmissionEvenWithoutDesignerRules()
    {
        var signup = Valid("junior", new JsonObject { ["junior:entrance"] = "on" });
        var (outcome, _) = Apply(signup);
        Assert.Contains("input_disabled", ErrorTypes(outcome, "junior"));
        Assert.DoesNotContain(13, outcome.Plan.TicketTypeIds);
    }

    [Fact]
    public void JuniorAdmissionCannotBeOmittedEvenWithoutDesignerRules()
    {
        var signup = Valid(category: "Juniordeltager", birthDate: Child);
        var (outcome, _) = Apply(signup);
        Assert.Contains("required", ErrorTypes(outcome, "junior"));
    }

    [Fact]
    public void ConflictingStaffJuniorAndReserveAdmissionsRequireStaffResolution()
    {
        var signup = Valid("junior", new JsonObject { ["junior:entrance"] = "on" }, "Juniordeltager", Child);
        var context = BaseContext with
        {
            OwnTickets = [TicketType(13) with { IsOfferedInSignup = false }, TicketType(14) with { IsOfferedInSignup = false }],
        };
        var (outcome, _) = Apply(signup, context);
        Assert.Contains("required", ErrorTypes(outcome, "junior"));
    }

    [Fact]
    public void JuniorOnlyCannotBuyOrdinaryFoodEvenWithoutDesignerRules()
    {
        var signup = Valid("junior", new JsonObject { ["junior:entrance"] = "on", ["junior:plus"] = "off" }, "Juniordeltager", Child);
        signup["food"] = new JsonObject { ["food:1"] = "101" };
        var (outcome, _) = Apply(signup);
        Assert.Contains("input_disabled", ErrorTypes(outcome, "food"));
        Assert.Empty(outcome.Plan.Foods);
    }

    [Theory]
    [InlineData("2012-03-24", true)]
    [InlineData("2012-03-25", false)]
    [InlineData("2021-03-25", true)]
    public void JuniorAgeIsEnforcedAtConventionStartEvenWithoutDesignerRules(string birthDate, bool rejected)
    {
        var signup = Valid("junior", new JsonObject { ["junior:entrance"] = "on", ["junior:plus"] = "off" }, "Juniordeltager", birthDate);
        var (outcome, _) = Apply(signup);
        Assert.Equal(rejected, outcome.HasErrors);
    }

    [Fact]
    public void JuniorAgeCannotBeInferredWithoutConventionStart()
    {
        var signup = Valid("junior", new JsonObject { ["junior:entrance"] = "on" }, "Juniordeltager", Child);
        var (outcome, _) = Apply(signup, BaseContext with { ConventionStart = null });
        Assert.Contains("option_disabled", ErrorTypes(outcome, "practical"));
    }

    [Theory]
    [InlineData("entry:partout")]
    [InlineData("sleeping:partout")]
    [InlineData("sleeping_area:regular")]
    [InlineData("misc:mattres")]
    public void JuniorOnlyCannotBuyOrdinaryAdmissionOrLodgingEvenWithoutDesignerRules(string key)
    {
        var signup = Valid("junior", new JsonObject { ["junior:entrance"] = "on", ["junior:plus"] = "off" }, "Juniordeltager", Child);
        signup["entry"] = new JsonObject { [key] = "on" };
        var (outcome, _) = Apply(signup);
        Assert.Contains("input_disabled", ErrorTypes(outcome, "entry"));
        Assert.Equal([13], outcome.Plan.TicketTypeIds);
    }

    [Theory]
    [InlineData("sleeping:partout")]
    [InlineData("sleeping_area:regular")]
    [InlineData("misc:mattres")]
    public void JuniorWithOrdinaryAdmissionCannotBuyOrdinaryLodgingEvenWithoutDesignerRules(string key)
    {
        var signup = Valid("junior", new JsonObject { ["junior:entrance"] = "on", ["junior:plus"] = "on" }, "Juniordeltager", Child);
        signup["entry"] = new JsonObject { ["entry:partout"] = "on", [key] = "on" };
        var (outcome, _) = Apply(signup);
        Assert.True(outcome.HasErrors);
        Assert.DoesNotContain(outcome.Plan.TicketTypeIds, id => id is 8 or 10 or 11 or 15);
    }

    [Fact]
    public void TheJuniorPage_IsDisabled_BeforeTheJuniorSignupOpens()
    {
        // The previous system only disabled the late pages; the junior page is left out of the page list before it opens, so it
        // can't be sent then either
        var signup = Valid("junior", new JsonObject { ["junior:entrance"] = "on" }, "Juniordeltager", Child);

        var (closed, _) = Apply(signup, BaseContext with { IsJuniorOpen = false });
        var (open, _) = Apply(signup.DeepClone().AsObject());

        Assert.Equal("page_disabled", (string?)closed.Categories["junior"]![0]!["warning"]);
        Assert.Empty(closed.Plan.TicketTypeIds);
        Assert.Equal([13], open.Plan.TicketTypeIds);
        Assert.Equal(100, open.Total);
    }

    // --- Field values (B2: checked on submit) ---

    public static TheoryData<string, string, string> WrongFields =>
        new()
        {
            { "participant", "Gæst", "wrong_enum" },
            { "country", "XX", "wrong_enum" },
            { "main_lang", "de", "wrong_enum" },
            { "medbringer_mobil", "ja", "wrong_enum" },
            { "work_area", "99", "wrong_enum" },
            { "knows_fastaval_from", "3", "wrong_enum" },
            { "birthdate", "24-03-1990", "invalid_date" },
            { "birthdate", "1929-12-31", "date_too_old" },
            { "birthdate", "2027-02-16", "date_too_future" },
            { "desired_activities", "256", "wrong_value" },
            { "desired_activities", "-1", "wrong_value" },
            { "gm_max", "1.5", "wrong_value" },
            { "fornavn", new string('a', 129), "too_long" },
            { "nickname", new string('a', 21), "too_long" },
        };

    [Theory]
    [MemberData(nameof(WrongFields))]
    public void AFieldWithAWrongValue_IsAnError(string key, string value, string type)
    {
        var signup = Valid();
        signup["practical"]![key] = value;

        var (outcome, _) = Apply(signup);

        Assert.Equal(type, (string?)outcome.Errors["practical"]![0]!["type"]);
        Assert.Equal(key, (string?)outcome.Errors["practical"]![0]!["id"]);
        Assert.DoesNotContain(key, LineKeys(outcome, "practical"));
    }

    [Fact]
    public void TheNickname_MayHave20Characters_CountedAsTheReaderSeesThem()
    {
        // B10: the previous system cut it to 17 bytes; it may now have 20 characters, an emoji counting as one
        var signup = Valid();
        signup["practical"]!["nickname"] = string.Concat(Enumerable.Repeat("👍🏽", 20));

        var (outcome, participant) = Apply(signup);

        Assert.False(outcome.HasErrors);
        // Each is a thumb and a skin tone: two surrogate pairs
        Assert.Equal(20 * 4, participant.Nickname!.Length);
    }

    [Fact]
    public void AnEmptyBirthDate_IsUnknown_AndAnEmptyKnowsFastavalFrom_IsZero()
    {
        var signup = Valid(birthDate: "");
        signup["practical"]!["knows_fastaval_from"] = "";

        var (outcome, participant) = Apply(signup);

        Assert.False(outcome.HasErrors);
        Assert.Null(participant.BirthDate);
        Assert.Equal(0, outcome.Plan.KnowsFastavalFrom);
    }

    [Fact]
    public void AnErrorMessage_SaysWhichValueWasWrong()
    {
        var signup = Valid();
        signup["practical"]!["country"] = "XX";

        var (outcome, _) = Apply(signup);

        AssertJson("""[{"type":"wrong_enum","id":"country","value":"XX"}]""", outcome.Errors["practical"]);
    }

    [Fact]
    public void ANumberValue_IsReadAsItsText()
    {
        // The browser sends texts; a JSON client may send numbers
        var signup = Valid("food", new JsonObject { ["food:1"] = 101 });
        signup["practical"]!["desired_activities"] = 2;

        var (outcome, participant) = Apply(signup);

        Assert.False(outcome.HasErrors);
        Assert.Equal(2, participant.DesiredActivities);
        Assert.Equal([new PlannedFood(101, Start)], outcome.Plan.Foods);
    }

    // --- Entrance and sleeping tickets ---

    [Theory]
    [InlineData(Child, 2)]
    [InlineData(Eighteen, 1)]
    [InlineData(Adult, 1)]
    public void ThePartoutEntrance_ForTheOwnAgeGroup_WinsOverAllAges(string birthDate, int ticketId)
    {
        // Agreed 2026-12-06: under 15 is Child, under 21 Young, else Adult; there is no Young type here, so All
        var (outcome, _) = Apply(Valid("entry", new JsonObject { ["entry:partout"] = "on" }, birthDate: birthDate));

        Assert.False(outcome.HasErrors, outcome.Errors.ToJsonString());
        Assert.Equal([ticketId], outcome.Plan.TicketTypeIds);
        Assert.Equal(
            Tickets.Single(ticket => ticket.Id == ticketId).Price,
            Number(Line(outcome, "entry", "entry:partout")["price"])
        );
    }

    [Theory]
    [InlineData(Adult, 3)]
    [InlineData("2012-03-24", 3)]
    [InlineData("2012-03-25", 2)]
    [InlineData(Child, 2)]
    public void TheAleaEntrance_IsForAleaMembersFrom15(string birthDate, int ticketId)
    {
        // The previous system: the Alea partout for Alea members of age_kid and over; the membership itself is a ticket too
        var signup = Valid(
            "entry",
            new JsonObject { ["entry:partout"] = "on", ["misc:alea"] = "on" },
            birthDate: birthDate
        );

        var (outcome, _) = Apply(signup);

        Assert.False(outcome.HasErrors, outcome.Errors.ToJsonString());
        Assert.Equal([ticketId, 17], outcome.Plan.TicketTypeIds);
    }

    [Fact]
    public void AnOrganizer_GetsTheOrganizerEntrance()
    {
        var (outcome, _) = Apply(Valid("entry", new JsonObject { ["entry:partout"] = "on" }, "Arrangør"));

        Assert.False(outcome.HasErrors, outcome.Errors.ToJsonString());
        Assert.Equal([4], outcome.Plan.TicketTypeIds);
    }

    [Fact]
    public void ADayTicketAndNightUseTheSpecificFieldAndConventionDate()
    {
        var signup = Valid("entry", new JsonObject { ["entry:1"] = "on", ["sleeping:1"] = "on" });
        var (valid, _) = Apply(signup);
        Assert.False(valid.HasErrors, valid.Errors.ToJsonString());
        Assert.Contains(6, valid.Plan.TicketTypeIds);
        Assert.Contains(11, valid.Plan.TicketTypeIds);

        var (missing, _) = Apply(signup, BaseContext with { Tickets = [] });
        var errors = missing.Errors["entry"]!.AsArray().Where(e => (string?)e?["type"] == "no_entry");
        Assert.Equal(["entry:1", "sleeping:1"], errors.Select(e => (string?)e?["id"]));
    }

    [Fact]
    public void AbsentMainConfigurationCannotCalculateOrAcceptARegistration()
    {
        var (result, _) = Apply(SeededSignup(), SeededContext() with { HasMainConfig = false });
        Assert.Equal(["signup_config_missing"], ErrorTypes(result, "practical"));
        Assert.Empty(result.Plan.TicketTypeIds);
        Assert.Equal(0, result.Total);
    }

    [Fact]
    public void TheTicks_MustMatchExactly()
    {
        // B5: an Alea member who is an organizer needs a type ticked for both; the previous system took the first that had one
        var signup = Valid("entry", new JsonObject { ["entry:partout"] = "on", ["misc:alea"] = "on" }, "Arrangør");

        var (outcome, _) = Apply(signup);

        AssertJson(
            """[{"age":36,"alea":true,"organizer":true,"type":"no_entry","info":"entry:partout on","id":"entry:partout"}]""",
            outcome.Errors["entry"]
        );
        Assert.Equal([17], outcome.Plan.TicketTypeIds);
    }

    [Theory]
    [InlineData(Adult, "several_entries")]
    [InlineData(Child, null)]
    public void SeveralTypesThatFit_IsAnError(string birthDate, string? error)
    {
        // The signup picks by the ticket types' fields, never by name, and needs exactly one
        var context = BaseContext with { Tickets = [.. Tickets, Ticket(5, 410, TicketKind.Entrance)] };

        var (outcome, _) = Apply(
            Valid("entry", new JsonObject { ["entry:partout"] = "on" }, birthDate: birthDate),
            context
        );

        Assert.Equal(Types(error), ErrorTypes(outcome, "entry"));
    }

    [Theory]
    [InlineData("entry:1", 6)]
    [InlineData("entry:2", 7)]
    [InlineData("sleeping:1", 11)]
    public void ADayTicket_IsTheTypeOnThatDay(string key, int ticketId)
    {
        // The previous system: day N is con.start + N - 1
        var (outcome, _) = Apply(Valid("entry", new JsonObject { [key] = "on" }));

        Assert.False(outcome.HasErrors, outcome.Errors.ToJsonString());
        Assert.Equal([ticketId], outcome.Plan.TicketTypeIds);
    }

    [Fact]
    public void ADayWithoutATicket_IsNoEntry()
    {
        var (outcome, _) = Apply(Valid("entry", new JsonObject { ["entry:9"] = "on" }));

        Assert.Equal(["no_entry"], ErrorTypes(outcome, "entry"));
    }

    [Theory]
    [InlineData("Deltager", false, false, 8)]
    [InlineData("Deltager", true, false, 8)]
    [InlineData("Arrangør", false, false, 9)]
    [InlineData("Arrangør", false, true, 10)]
    [InlineData("Deltager", false, true, 10)]
    public void ThePartoutSleeping_IgnoresAlea_AndFamilyWinsOverOrganizer(
        string category,
        bool alea,
        bool family,
        int ticketId
    )
    {
        // Agreed 2026-12-06: the signup never picks a sleeping type for Alea members. FastaFamily is read from the
        // same page, as in the previous system.
        var entry = new JsonObject { ["sleeping:partout"] = "on" };
        if (alea)
            entry["misc:alea"] = "on";
        if (family)
            entry["sleeping_area:family"] = "on";

        var (outcome, participant) = Apply(Valid("entry", entry, category));

        Assert.False(outcome.HasErrors, outcome.Errors.ToJsonString());
        Assert.Equal(ticketId, outcome.Plan.TicketTypeIds[0]);
        Assert.Equal(family ? new[] { SleepingArea.Family } : [], participant.SleepingAreas);
    }

    [Theory]
    [InlineData("sleeping:1")]
    [InlineData("sleeping:partout")]
    public void ChildLodgingRequiresTheConfiguredFamilyPass(string ticket)
    {
        var (outcome, _) = Apply(Valid("entry", new JsonObject { [ticket] = "on" }, birthDate: Child));

        Assert.Contains("family_sleeping_required", ErrorTypes(outcome, "entry"));
        Assert.Empty(outcome.Plan.TicketTypeIds);
    }

    [Fact]
    public void ChildFamilySignupCannotAlsoChooseTheStandardDorm()
    {
        var entry = new JsonObject
        {
            ["sleeping:partout"] = "on",
            ["sleeping_area:family"] = "on",
            ["sleeping_area:regular"] = "on",
        };

        var (outcome, participant) = Apply(Valid("entry", entry, birthDate: Child));

        Assert.Equal(["input_disabled"], ErrorTypes(outcome, "entry"));
        Assert.Equal([SleepingArea.Family], participant.SleepingAreas);
    }

    [Fact]
    public void ATicketThatDependsOnAge_NeedsTheBirthDate()
    {
        var signup = Valid(
            "entry",
            new JsonObject { ["entry:partout"] = "on", ["sleeping:1"] = "on" },
            birthDate: null
        );

        var (outcome, _) = Apply(signup);

        AssertJson(
            """[{"type":"no_age","id":"entry:partout"},{"type":"no_age","id":"sleeping:1"}]""",
            outcome.Errors["entry"]
        );
    }

    [Fact]
    public void TheOrderOfThePagesAndKeys_DoesNotMatter()
    {
        // B3: the previous system read the age, Alea membership and category as it came to them, so an entrance before the birth
        // date or the Alea tick got the wrong type
        var signup = new JsonObject
        {
            ["entry"] = new JsonObject { ["entry:partout"] = "on", ["misc:alea"] = "on" },
            ["practical"] = Valid()["practical"]!.DeepClone(),
        };

        var (outcome, _) = Apply(signup);

        Assert.False(outcome.HasErrors, outcome.Errors.ToJsonString());
        Assert.Equal([3, 17], outcome.Plan.TicketTypeIds);
    }

    [Theory]
    [InlineData(1, 13, 100)]
    [InlineData(2, 14, 110)]
    public void TheJuniorEntrance_IsTheReserve_OnceTheJuniorTicketsAreGone(int juniors, int ticketId, int price)
    {
        // The previous system: max_junior_tickets against the junior participants (annulled ones aren't counted, agreed 2026-12-06)
        var signup = Valid("junior", new JsonObject { ["junior:entrance"] = "on" }, "Juniordeltager", Child);

        var (outcome, _) = Apply(signup, BaseContext with { JuniorParticipantCount = juniors });

        Assert.Equal([ticketId], outcome.Plan.TicketTypeIds);
        Assert.Equal(price, outcome.Total);
    }

    [Theory]
    [InlineData(0, 0, 13)]
    [InlineData(1, 1, 14)]
    [InlineData(2, 1, 14)]
    public void JuniorVacancyIsHeldForManualSelection(int juniors, int reserves, int expectedTicket)
    {
        var signup = Valid("junior", new JsonObject { ["junior:entrance"] = "on" }, "Juniordeltager", Child);
        var (outcome, _) = Apply(signup, BaseContext with { JuniorParticipantCount = juniors, JuniorReserveCount = reserves });
        Assert.Equal([expectedTicket], outcome.Plan.TicketTypeIds);
    }

    [Fact]
    public void AParent_GetsTheParentTicket_FirstInTheEntryBreakdown()
    {
        // Fixed (agreed 2026-12-06): the previous system put the parent ticket in the entry part, and the entry page then
        // overwrote it. The line is there whichever page comes first.
        var signup = new JsonObject
        {
            ["entry"] = new JsonObject { ["misc:mattres"] = "on" },
            ["practical"] = Valid("Forælder")["practical"]!.DeepClone(),
        };

        var (outcome, participant) = Apply(signup);

        Assert.False(outcome.HasErrors, outcome.Errors.ToJsonString());
        Assert.Equal(ParticipantCategory.ParentId, participant.CategoryId);
        Assert.Equal([12, 15], outcome.Plan.TicketTypeIds);
        AssertJson(
            """
            [{"key":"parent","value":"on","price":200},{"key":"misc:mattres","value":"on","price":50},
             {"key":"sub_total","value":250}]
            """,
            outcome.Categories["entry"]
        );
        Assert.Equal(250, outcome.Total);
    }

    [Fact]
    public void AParent_WithoutTheEntryPage_StillGetsTheEntryLine()
    {
        var (outcome, _) = Apply(Valid("Forælder"));

        AssertJson(
            """[{"key":"parent","value":"on","price":200},{"key":"sub_total","value":200}]""",
            outcome.Categories["entry"]
        );
        Assert.Equal(200, outcome.Total);
        Assert.Equal(200, outcome.Plan.OriginalPrice);
    }

    [Fact]
    public void AParent_WithoutAParentTicketType_IsAnError()
    {
        var context = BaseContext with { Tickets = [.. Tickets.Where(ticket => ticket.Kind != TicketKind.Parent)] };

        var (outcome, _) = Apply(Valid("Forælder"), context);

        Assert.Equal(["no_entry"], ErrorTypes(outcome, "entry"));
        Assert.Equal("parent", (string?)outcome.Errors["entry"]![0]!["info"]);
    }

    // --- The other tickets ---

    [Theory]
    [InlineData(Seventeen, null)]
    [InlineData(Eighteen, 16)]
    public void TheSparklingWine_IsFor18AndOver(string birthDate, int? ticketId)
    {
        var (outcome, _) = Apply(Valid("entry", new JsonObject { ["misc:party1"] = "on" }, birthDate: birthDate));

        if (ticketId == null)
        {
            AssertJson("""[{"type":"wine_too_young","id":"misc:party1","age":17}]""", outcome.Errors["entry"]);
            Assert.Empty(outcome.Plan.TicketTypeIds);
        }
        else
        {
            Assert.False(outcome.HasErrors);
            Assert.Equal([ticketId.Value], outcome.Plan.TicketTypeIds);
        }
    }

    [Theory]
    [InlineData(Child, false)]
    [InlineData(Adult, true)]
    public void ChildrenPayNoTicketFee(string birthDate, bool pays)
    {
        // The previous system: no fee under age_kid, and no line either
        var (outcome, _) = Apply(Valid("entry", new JsonObject { ["misc:ticket_fee"] = "on" }, birthDate: birthDate));

        Assert.False(outcome.HasErrors);
        Assert.Equal(pays ? new[] { 18 } : [], outcome.Plan.TicketTypeIds);
        Assert.Equal(pays ? new[] { "misc:ticket_fee", "sub_total" } : [], LineKeys(outcome, "entry"));
    }

    [Theory]
    [InlineData("misc:extra_support", "350", 21)]
    [InlineData("misc:extra_support", "100 kr.", 20)]
    [InlineData("misc:extra_support", "99999", 23)]
    [InlineData("misc:secret_support", "200", 22)]
    public void Support_BuysTheUncleOfThatManyWholeHundreds_AtMost1500(string key, string amount, int ticketId)
    {
        // The previous system: min(15, intval($value / 100)) hundreds; the line shows "on"
        var (outcome, _) = Apply(Valid("entry", new JsonObject { [key] = amount }));

        Assert.False(outcome.HasErrors, outcome.Errors.ToJsonString());
        Assert.Equal([ticketId], outcome.Plan.TicketTypeIds);
        Assert.Equal("on", (string?)Line(outcome, "entry", key)["value"]);
    }

    [Fact]
    public void SupportBelow100_BuysNothing()
    {
        var (outcome, _) = Apply(Valid("entry", new JsonObject { ["misc:extra_support"] = "99" }));

        Assert.False(outcome.HasErrors);
        Assert.Empty(outcome.Plan.TicketTypeIds);
        Assert.Null(outcome.Categories["entry"]);
    }

    [Fact]
    public void SupportWithoutATypeOfThatPrice_IsAnError()
    {
        var (outcome, _) = Apply(Valid("entry", new JsonObject { ["misc:extra_support"] = "250" }));

        Assert.Equal(["no_entry"], ErrorTypes(outcome, "entry"));
    }

    [Fact]
    public void ACheckbox_SendsOnOrOff()
    {
        // B2: "off" is skipped, anything but "on" is wrong
        var signup = Valid(
            "entry",
            new JsonObject
            {
                ["misc:mattres"] = "yes",
                ["misc:fastaval_bus"] = "off",
                ["misc:pony"] = "on",
            }
        );

        var (outcome, _) = Apply(signup);

        AssertJson(
            """[{"type":"wrong_enum","id":"misc:mattres","value":"yes"},{"type":"no_field","info":"misc pony"}]""",
            outcome.Errors["entry"]
        );
        Assert.Empty(outcome.Plan.TicketTypeIds);
    }

    [Fact]
    public void TheSleepingAreas_AreCollected_AndAnUnknownOneIsAnError()
    {
        var signup = Valid(
            "entry",
            new JsonObject { ["sleeping_area:regular"] = "on", ["sleeping_area:attic"] = "on" }
        );

        var (outcome, participant) = Apply(signup);

        Assert.Equal([SleepingArea.Regular], participant.SleepingAreas);
        AssertJson("""[{"type":"unknown_sleeping_area","id":"sleeping_area:attic"}]""", outcome.Errors["entry"]);
    }

    [Theory]
    [InlineData("Deltager", false)]
    [InlineData("Arrangør", true)]
    public void OnlyAnOrganizerCanChooseTheOrganizerDormWithoutAFormRule(string category, bool allowed)
    {
        var context = WithItems("entry", Item("sleeping_area:organizer", type: "checkbox"));
        var signup = Valid("entry", new JsonObject { ["sleeping_area:organizer"] = "on" }, category);

        var (outcome, participant) = Apply(signup, context);

        Assert.Equal(allowed, participant.SleepingAreas.Contains(SleepingArea.Organizer));
        if (allowed)
        {
            Assert.False(outcome.HasErrors);
        }
        else
        {
            AssertJson(
                """[{"type":"input_disabled","id":"sleeping_area:organizer"}]""",
                outcome.Errors["entry"]
            );
        }
    }

    // --- Food ---

    [Fact]
    public void Food_IsAFoodTypeOfTheServing()
    {
        var (outcome, _) = Apply(Valid("food", new JsonObject { ["food:1"] = "101", ["food:2"] = "103" }));

        Assert.False(outcome.HasErrors);
        Assert.True(outcome.Plan.ReplacesFoods);
        Assert.Equal([new PlannedFood(101, Start), new PlannedFood(103, Start)], outcome.Plan.Foods);
        AssertJson(
            """
            [{"key":"food:1","value":"101","price":40},{"key":"food:2","value":"103","price":60},
             {"key":"sub_total","value":100}]
            """,
            outcome.Categories["food"]
        );
    }

    [Fact]
    public void AFoodTypeThatIsNotOnTheServing_IsNoFood()
    {
        var (outcome, _) = Apply(Valid("food", new JsonObject { ["food:2"] = "101", ["food:99"] = "101" }));

        AssertJson(
            """[{"type":"no_food","info":"food:2 101"},{"type":"no_food","info":"food:99 101"}]""",
            outcome.Errors["food"]
        );
        Assert.Empty(outcome.Plan.Foods);
    }

    [Fact]
    public void AnEmptyFoodPage_StillReplacesTheFood()
    {
        // The previous system removed the participant's food when the page was sent
        var (outcome, _) = Apply(Valid("food", new JsonObject()));

        Assert.True(outcome.Plan.ReplacesFoods);
        Assert.False(outcome.Plan.ReplacesWishes);
        Assert.Null(outcome.Categories["food"]);
    }

    [Fact]
    public void FinancialSupport_TheFreeMealsGoByDate_AndTheLeftoversAreAWarning()
    {
        // B3: the previous system gave the free meals to the first meals sent; they go by date like the participant's price
        var signup = Valid(
            "food",
            new JsonObject
            {
                ["food:4"] = "106",
                ["food:3"] = "104",
                ["food:1"] = "101",
            }
        );
        signup["practical"]!["financial_struggle"] = "on";

        var (outcome, participant) = Apply(signup);

        Assert.False(outcome.HasErrors, outcome.Errors.ToJsonString());
        Assert.True(participant.FinancialSupport);
        Assert.Equal(
            [45m, 0m, 0m],
            outcome.Categories["food"]!.AsArray().Take(3).Select(line => Number(line!["price"]))
        );
        Assert.Equal(45, outcome.Total);
        AssertJson(
            """
            {"special_module":"food","warning":"unused_food_credits","key":"financial_struggle","breakfast_remaining":0,
             "dinner_remaining":2}
            """,
            outcome.Categories["practical"]!.AsArray().Single(line => line!["warning"] != null)
        );
    }

    [Fact]
    public void FinancialSupport_WithoutFood_IsAnError()
    {
        var signup = Valid();
        signup["practical"]!["financial_struggle"] = "on";

        var (outcome, _) = Apply(signup);

        AssertJson(
            """[{"type":"no_food_credits_used","id":"financial_struggle","module":"food"}]""",
            outcome.Errors["practical"]
        );
    }

    // --- Hero availability ---

    [Fact]
    public void HeroAvailability_IsSentByDateAndTimeOfDay()
    {
        // B11: the previous system sent a weekday number and counted from con.start as if it were a Wednesday
        var signup = Valid(
            "hero",
            new JsonObject { ["hero:2027-03-24-morning"] = "on", ["hero:2027-03-29-evening"] = "on" }
        );

        var (outcome, _) = Apply(signup);

        Assert.False(outcome.HasErrors);
        Assert.Equal(
            [
                new PlannedHeroAvailability(Start, HeroPeriod.Morning),
                new PlannedHeroAvailability(Start.AddDays(5), HeroPeriod.Evening),
            ],
            outcome.Plan.HeroAvailability
        );
    }

    [Theory]
    [InlineData("hero:2027-03-23-morning", "unknown_day")]
    [InlineData("hero:2027-03-30-morning", "unknown_day")]
    [InlineData("hero:onsdag-morning", "unknown_day")]
    [InlineData("hero:2027-03-24-night", "unknown_time")]
    [InlineData("hero:2027-03-24", "unknown_time")]
    public void HeroAvailability_OutsideTheConvention_IsAnError(string key, string type)
    {
        var (outcome, _) = Apply(Valid("hero", new JsonObject { [key] = "on" }));

        Assert.Equal([type], ErrorTypes(outcome, "hero"));
        Assert.Empty(outcome.Plan.HeroAvailability);
    }

    // --- Activities ---

    // The activity page with a partout entrance, so every day's runs can be picked (9c: the day filter)
    private static JsonObject Activities(JsonObject items, string category = "Deltager", string? birthDate = Adult)
    {
        var signup = Valid("activity", items, category, birthDate);
        if (category != "Juniordeltager")
            signup["entry"] = new JsonObject { ["entry:partout"] = "on" };
        return signup;
    }

    [Theory]
    [InlineData("2", 30)]
    [InlineData("5", 0)]
    [InlineData("6", 30)]
    public void AnActivityValue_IsAPriority_OrGameMaster(string value, int price)
    {
        // With 4 priorities: 1–4 play with that priority, 5 is game master, 6 game master and play with priority 1.
        // B6: only playing costs the activity's price.
        var (outcome, _) = Apply(Activities(new JsonObject { ["activity:1"] = value }));

        PlannedWish[] expected = value switch
        {
            "2" => [new(1, RunSeatRole.Player, 2)],
            "5" => [new(1, RunSeatRole.GameMaster, 0)],
            _ => [new(1, RunSeatRole.GameMaster, 0), new(1, RunSeatRole.Player, 1)],
        };
        Assert.False(outcome.HasErrors, outcome.Errors.ToJsonString());
        Assert.True(outcome.Plan.ReplacesWishes);
        Assert.Equal(expected, outcome.Plan.Wishes);
        AssertJson(
            $$"""{"key":"activity:1","value":{{value}},"price":{{price}}}""",
            Line(outcome, "activity", "activity:1")
        );
    }

    [Theory]
    [InlineData("activity:1", "0", "wrong_value")]
    [InlineData("activity:1", "7", "wrong_value")]
    [InlineData("activity:1", "x", "wrong_value")]
    [InlineData("activity:99", "1", "no_run")]
    [InlineData("activity:x", "1", "no_run")]
    public void AnActivityValueOrRunThatDoesNotExist_IsAnError(string key, string value, string type)
    {
        var (outcome, _) = Apply(Valid("activity", new JsonObject { [key] = value }));

        Assert.Equal([type], ErrorTypes(outcome, "activity"));
        Assert.Empty(outcome.Plan.Wishes);
    }

    [Theory]
    [InlineData(Eighteen, "age_max")]
    [InlineData(Seventeen, null)]
    [InlineData(null, "no_age")]
    public void MaximumAgeIsInclusiveAtConventionStart(string? birthDate, string? error)
    {
        var (outcome, _) = Apply(Activities(new JsonObject { ["activity:2"] = "1" }, birthDate: birthDate),
            WithRuns(Run(2, 11) with { MaxAge = 17 }));
        Assert.Equal(Types(error), ErrorTypes(outcome, "activity"));
        Assert.Equal(error is null ? 1 : 0, outcome.Plan.Wishes.Count);
    }

    [Theory]
    [InlineData(Child, 6, 9, "age_max")]
    [InlineData(Child, 6, 10, null)]
    [InlineData(Child, 10, 12, null)]
    [InlineData(Child, 11, 13, "age_min")]
    [InlineData("2013-11-09", 13, 14, null)]
    [InlineData("2014-11-09", 13, 14, "age_min")]
    [InlineData("2013-11-09", 10, 12, "age_max")]
    public void JuniorGroupEnforcesInclusiveAgeAgainstForgedChoice(string birthDate, int minimum, int maximum, string? error)
    {
        var run = Run(1, 10, type: ActivityType.Junior, day: 4) with { JuniorSignupGroupId = 100, MinAge = minimum, MaxAge = maximum };
        var context = WithRuns(run) with
        {
            JuniorGroups = new Dictionary<int, JuniorGroupOption> { [100] = new(100, 10, run.Day, 0, 0, [run]) },
        };
        var (outcome, _) = Apply(Activities(new JsonObject { ["activity-group:100"] = "1" }, "Juniordeltager", birthDate), context);
        Assert.Equal(Types(error), ErrorTypes(outcome, "activity"));
        Assert.Equal(error is null ? 1 : 0, outcome.Plan.JuniorGroupWishes.Count);
    }

    [Theory]
    [InlineData(Seventeen, "age_min")]
    [InlineData(null, "no_age")]
    [InlineData(Eighteen, null)]
    public void AnActivityWithAMinimumAge_NeedsTheAge(string? birthDate, string? type)
    {
        var (outcome, _) = Apply(Activities(new JsonObject { ["activity:2"] = "1" }, birthDate: birthDate));

        Assert.Equal(Types(type), ErrorTypes(outcome, "activity"));
        if (type == "age_min")
        {
            AssertJson(
                """[{"type":"age_min","id":"activity:2","age":17,"min_age":18,"activity":11,"module":"activities"}]""",
                outcome.Errors["activity"]
            );
        }
    }

    [Theory]
    [InlineData("2009-03-25", "1", "age_min")]
    [InlineData("2009-03-25", "5", "age_min")]
    [InlineData("2009-03-25", "6", "age_min")]
    [InlineData(Eighteen, "1", null)]
    [InlineData(Eighteen, "5", null)]
    [InlineData(Eighteen, "6", null)]
    public void MinimumAgeAppliesToEveryChoiceOnTheConventionStart(string birthDate, string choice, string? type)
    {
        var (outcome, _) = Apply(Activities(new JsonObject { ["activity:2"] = choice }, birthDate: birthDate),
            WithRuns(Run(2, 11, minAge: 18)));
        Assert.Equal(Types(type), ErrorTypes(outcome, "activity"));
        if (type is not null)
        {
            Assert.Empty(outcome.Plan.Wishes);
            Assert.Equal("activity:2", outcome.Errors["activity"]![0]!["id"]!.GetValue<string>());
        }
        else Assert.NotEmpty(outcome.Plan.Wishes);
    }

    [Theory]
    [InlineData("1", "full_run")]
    [InlineData("6", "full_run")]
    [InlineData("5", null)]
    public void AFullRun_OnlyTakesGameMasters(string value, string? type)
    {
        var (outcome, _) = Apply(Activities(new JsonObject { ["activity:3"] = value }));

        Assert.Equal(Types(type), ErrorTypes(outcome, "activity"));
    }

    [Fact]
    public void AGameMasterWish_OnAnActivityWithoutGameMasters_IsRefused()
    {
        // B7 (agreed 2026-12-06): the previous system saved it
        var (outcome, _) = Apply(Activities(new JsonObject { ["activity:2"] = "5" }));

        AssertJson("""[{"type":"no_game_masters","activity":11,"module":"activities"}]""", outcome.Errors["activity"]);
        Assert.Empty(outcome.Plan.Wishes);
    }

    [Fact]
    public void TheActivityLanguages_AreCollected_AndAnUnknownOneIsAnError()
    {
        var signup = Valid(
            "activity",
            new JsonObject
            {
                ["activity_language:engelsk"] = "on",
                ["activity_language:dansk"] = "on",
                ["activity_language:klingon"] = "on",
            }
        );

        var (outcome, participant) = Apply(signup);

        Assert.Equal([ParticipantLanguage.Danish, ParticipantLanguage.English], participant.ActivityLanguages);
        AssertJson("""[{"type":"unknown_language","id":"activity_language:klingon"}]""", outcome.Errors["activity"]);
    }

    [Fact]
    public void TheActivityLanguagesAndSleepingAreas_AreAlwaysSet()
    {
        // The previous system set both from what was sent, also when nothing was
        var (_, participant) = Apply(Valid());

        Assert.Empty(participant.ActivityLanguages);
        Assert.Empty(participant.SleepingAreas);
    }

    // --- Wear ---

    private static JsonObject WearOrder(JsonNode wearId, JsonNode amount, JsonNode? attributes = null)
    {
        var order = new JsonObject { ["wear_id"] = wearId, ["amount"] = amount };
        if (attributes != null)
            order["attributes"] = attributes;
        return order;
    }

    private static JsonObject Wear(string category, params JsonNode[] orders) =>
        Valid("wear", new JsonObject { ["wear_orders"] = new JsonArray(orders) }, category);

    [Fact]
    public void AWearOrder_CostsThePriceForTheCategory_TimesTheAmount()
    {
        var (outcome, _) = Apply(Wear("Deltager", WearOrder(1, 2, new JsonObject { ["size"] = 201 })));

        Assert.False(outcome.HasErrors, outcome.Errors.ToJsonString());
        Assert.True(outcome.Plan.ReplacesWearOrders);
        var order = Assert.Single(outcome.Plan.WearOrders);
        Assert.Equal((11, 2), (order.WearPriceId, order.Amount));
        Assert.Equal([201], order.AttributeIds);
        AssertJson(
            """
            [{"special_module":"wear","key":"wear_orders","value":{"wear_id":1,"amount":2,"attributes":{"size":201}},
              "wear_id":1,"price":300,"amount":2,"attributes":{"size":201},"single_price":150},
             {"key":"sub_total","value":300}]
            """,
            outcome.Categories["wear"]
        );
    }

    [Fact]
    public void TheAttributes_MayBeAList_AndTheAmountAText()
    {
        var (outcome, _) = Apply(Wear("Deltager", WearOrder(1, "1", new JsonArray(202))));

        Assert.False(outcome.HasErrors, outcome.Errors.ToJsonString());
        Assert.Equal([202], outcome.Plan.WearOrders.Single().AttributeIds);
    }

    [Theory]
    [InlineData("Juniordeltager", 3, 31, 80)]
    [InlineData("Arrangør", 1, 12, 0)]
    public void Wear_CostsTheCategorysPrice_ElseTheParticipantsPrice(
        string category,
        int wearId,
        int priceId,
        int price
    )
    {
        // B16 (agreed 2026-12-06): the previous system's charged price
        var attributes = wearId == 1 ? new JsonArray(201) : null;

        var (outcome, _) = Apply(Wear(category, WearOrder(wearId, 1, attributes)));

        Assert.Empty(ErrorTypes(outcome, "wear"));
        Assert.Equal(priceId, outcome.Plan.WearOrders.Single().WearPriceId);
        Assert.Equal(price, outcome.Total);
    }

    [Fact]
    public void WearWithoutAPriceForTheCategoryOrParticipants_IsAnError()
    {
        var (outcome, _) = Apply(Wear("Deltager", WearOrder(2, 1)));

        AssertJson(
            """[{"type":"no_wear_price","module":"wear","info":"wear_order","user_category_id":1,"wear_id":2}]""",
            outcome.Errors["wear"]
        );
    }

    [Theory]
    [InlineData("Deltager", 1, 11, 10)]
    [InlineData("Deltager", 1, 0, 10)]
    [InlineData("Arrangør", 2, 3, 2)]
    public void TheAmount_IsFrom1ToTheWearsMaximum(string category, int wearId, int amount, int max)
    {
        // The previous system: max_order, or 10 when it is 0
        var (outcome, _) = Apply(Wear(category, WearOrder(wearId, amount, wearId == 1 ? new JsonArray(201) : null)));

        var error = Error(outcome, "wear", "wear_order_range");
        Assert.Equal(max, (int)error["max_order"]!);
        Assert.Empty(outcome.Plan.WearOrders);
    }

    public static TheoryData<int, string> WrongAttributes =>
        new()
        {
            { 1, "{}" },
            { 1, "[203]" },
            { 1, "[201, 202]" },
            { 1, "[999]" },
            { 1, "\"S\"" },
            { 3, "[201]" },
        };

    [Theory]
    [MemberData(nameof(WrongAttributes))]
    public void TheAttributes_MustBeOneChoiceOfAVariant(int wearId, string attributes)
    {
        // Checked since 2026-11-26; the previous system saved what it was sent
        var (outcome, _) = Apply(Wear("Deltager", WearOrder(wearId, 1, JsonNode.Parse(attributes))));

        Assert.Equal(["wear_order_fail"], ErrorTypes(outcome, "wear"));
    }

    [Fact]
    public void EveryWrongWearOrder_IsReported()
    {
        // The previous system stopped at the first order out of range
        var (outcome, _) = Apply(
            Wear("Deltager", WearOrder(9, 1), WearOrder(1, 11, new JsonArray(201)), JsonValue.Create("x")!)
        );

        Assert.Equal(["no_wear", "wear_order_range", "no_wear"], ErrorTypes(outcome, "wear"));
    }

    [Fact]
    public void Wear_NeedsTheCategory()
    {
        var signup = new JsonObject { ["wear"] = new JsonObject { ["wear_orders"] = new JsonArray(WearOrder(3, 1)) } };

        var (outcome, _) = Apply(signup);

        AssertJson("""[{"type":"no_user_category","info":"wear_orders"}]""", outcome.Errors["wear"]);
    }

    [Fact]
    public void WearOrders_MustBeAList()
    {
        var (outcome, _) = Apply(Valid("wear", new JsonObject { ["wear_orders"] = "1" }));

        AssertJson("""[{"type":"wrong_value","id":"wear_orders"}]""", outcome.Errors["wear"]);
    }

    // --- After all pages ---

    [Fact]
    public void AnOrganizer_MustPickAnOrganizerArea()
    {
        var signup = Valid("Arrangør");
        signup["practical"]!.AsObject().Remove("work_area");

        var (outcome, _) = Apply(signup);

        AssertJson("""{"organizer":[{"type":"no_organizer_selection","id":"participant"}]}""", outcome.Errors);
    }

    [Theory]
    [InlineData("1", true, null)]
    [InlineData("2", true, 12)]
    [InlineData("5", false, 12)]
    public void RetiredOwnGameField_IsIgnoredAndDoesNotOverwriteHistory(string area, bool isAuthor, int? historicalGameId)
    {
        var signup = Valid("Arrangør");
        signup["practical"]!["work_area"] = area;
        signup["practical"]!["game_id"] = "10"; // Old browser draft
        var participant = new Participant { GameActivityId = historicalGameId };

        var outcome = SignupEngine.Apply(signup, BaseContext, participant);

        Assert.False(outcome.HasErrors, outcome.Errors.ToJsonString());
        Assert.Equal(isAuthor, participant.IsAuthorOrDesigner);
        Assert.Equal(historicalGameId, participant.GameActivityId);
        Assert.DoesNotContain("game_id", LineKeys(outcome, "practical"));
    }

    [Theory]
    [InlineData("off")]
    [InlineData(null)]
    public void TheGdprConsent_MustBeGiven(string? value)
    {
        // B9: the previous system only checked that it was sent
        var signup = Valid();
        signup["practical"]!.AsObject().Remove("gdpr_accept");
        if (value != null)
            signup["practical"]!["gdpr_accept"] = value;

        var (outcome, _) = Apply(signup);

        AssertJson("""[{"type":"required","id":"gdpr_accept"}]""", outcome.Errors["practical"]);
        Assert.False(outcome.Plan.GdprAccepted);
    }

    [Theory]
    [InlineData(null, "required")]
    [InlineData("none", "pronouns_fail")]
    [InlineData("fsfs", "pronouns_fail")]
    [InlineData("ask", null)]
    [InlineData("fsfo", null)]
    public void Pronouns_AreRequired(string? value, string? type)
    {
        // Agreed 2026-11-21: the previous system's "none" isn't a choice any more
        var signup = Valid();
        signup["practical"]!.AsObject().Remove("pronouns");
        if (value != null)
            signup["practical"]!["pronouns"] = value;

        var (outcome, participant) = Apply(signup);

        Assert.Equal(Types(type), ErrorTypes(outcome, "practical"));
        if (type == null)
            Assert.Equal(value, participant.Pronouns);
    }

    [Fact]
    public void TheJuniorContact_IsCollected_AndTheNotesSet()
    {
        var signup = Valid(
            "junior",
            new JsonObject
            {
                ["junior:entrance"] = "on",
                ["junior:contact_name"] = "Kontakt Person",
                ["junior:contact_number"] = "12345678",
                ["junior:contact_mail"] = "kontakt@example.invalid",
                ["junior:plus"] = "on",
                ["note:junior_comment"] = "Glæder mig",
            },
            "Juniordeltager",
            Child
        );
        signup["entry"] = new JsonObject { ["entry:partout"] = "on" };
        signup["extra"] = new JsonObject { ["note:comment"] = "Hej" };
        signup["hero"] = new JsonObject { ["note:gds"] = "" };

        var (outcome, participant) = Apply(signup);

        Assert.False(outcome.HasErrors, outcome.Errors.ToJsonString());
        Assert.Equal(
            "Navn: Kontakt Person\nTelefon: 12345678\nEmail: kontakt@example.invalid\n",
            participant.JuniorContact
        );
        Assert.Equal("Glæder mig", participant.JuniorComment);
        Assert.Equal("Hej", participant.CommentNote);
        Assert.Equal("", participant.HeroForceNote);
        // An empty note has no line
        Assert.Null(outcome.Categories["hero"]);
    }

    [Fact]
    public void TheTotal_AddsUpThePages()
    {
        var signup = Valid("entry", new JsonObject { ["entry:partout"] = "on" });
        signup["food"] = new JsonObject { ["food:1"] = "101" };
        signup["activity"] = new JsonObject { ["activity:1"] = "1" };

        var (outcome, _) = Apply(signup);

        Assert.False(outcome.HasErrors, outcome.Errors.ToJsonString());
        Assert.Equal(400 + 40 + 30, outcome.Total);
        Assert.Equal(outcome.Total, outcome.Plan.OriginalPrice);
        Assert.Equal(400, Number(Line(outcome, "entry", "sub_total")["value"]));
    }

    // The previous system's own form and config modules (Data/Seed/Signup)
    private static readonly Dictionary<string, SignupPageDefinition> SeededPages = SignupFormSeed
        .ReadResources("pages")
        .ToDictionary(
            page => page.Key,
            page => SignupFormJson.ParsePage(SignupFormSeed.PageFromSeed(page.Key, page.Json))
        );

    private static JsonObject SeededConfig(string key) =>
        SignupFormJson.ParseConfig(
            SignupFormSeed.ConfigFromSeed(SignupFormSeed.ReadResources("config").Single(c => c.Key == key).Json)
        );

    // A signup of the seeded form, filled the way its signup client sends it: no_submit items (email-confirm,
    // use_nickname, together:*) aren't sent. With a partout entrance the together page needs one of its duties
    // (require_one_if); the hero help shows by what it sends, and then needs 3 cells of the hero grid.
    private static JsonObject SeededSignup() =>
        JsonNode
            .Parse(
                """
                {
                  "welcome": { "gdpr_accept": "on" },
                  "practical": {
                    "fornavn": "Test", "efternavn": "Testesen", "adresse1": "Testvej 1", "postnummer": "8000",
                    "by": "Testby", "country": "DK", "mobiltlf": "12345678", "medbringer_mobil": "on",
                    "birthdate": "1990-05-01", "email": "test@example.invalid", "main_lang": "da",
                    "pronouns": "ask", "participant": "Deltager", "misc:alea": "off", "knows_fastaval_from": "7"
                  },
                  "entry": {
                    "misc:ticket_fee": "on", "entry:partout": "on", "sleeping:partout": "on",
                    "sleeping_area:regular": "on"
                  },
                  "together": {
                    "junior_gm": "off", "desired_diy_shifts": "1", "supergds": "off", "note:gds": "",
                    "hero:2027-03-25-morning": "on", "hero:2027-03-26-afternoon": "on", "hero:2027-03-27-evening": "on"
                  }
                }
                """
            )!
            .AsObject();

    [Fact]
    public void ASignupOfTheSeededForm_HasNoErrors()
    {
        var (outcome, participant) = Apply(SeededSignup(), SeededContext());

        Assert.False(outcome.HasErrors, outcome.Errors.ToJsonString());
        Assert.Equal([18, 1, 8], outcome.Plan.TicketTypeIds);
        Assert.Equal(15 + 400 + 150, outcome.Total);
        Assert.Equal("Testesen", participant.LastName);
        Assert.Equal(1, participant.DesiredHeroTasks);
        Assert.Equal(3, outcome.Plan.HeroAvailability.Count);
    }

    // The seeded form with its main module as the signup reads it (with the computed values) and its hero grid
    private static Context SeededContext(SignupPublicContent.MainConfigValues? values = null) =>
        BaseContext with
        {
            Pages = SeededPages,
            MainConfig = SignupPublicContent.MainConfig(
                SeededConfig("main").ToJsonString(),
                values
                    ?? new SignupPublicContent.MainConfigValues { ConventionStart = Start, IsJuniorSignupOpen = true }
            ),
            Hero = SignupEngineLoader.HeroGridOf(SeededConfig("hero")),
        };

    private static SignupPublicContent.MainConfigValues SeededValues(int financialSupport = 0, int juniors = 0) =>
        new()
        {
            ConventionStart = Start,
            IsJuniorSignupOpen = true,
            FinancialSupportCount = financialSupport,
            JuniorParticipantCount = juniors,
        };

    // The synthetic form with these items in place of the page's own ones of the same id, in its first section
    private static Context WithItems(string pageKey, params SignupItemDefinition[] items)
    {
        var page = Pages[pageKey];
        var ids = items.Select(item => item.FieldKey).ToHashSet();
        var first = page.Sections![0];
        var pages = new Dictionary<string, SignupPageDefinition>(Pages)
        {
            [pageKey] = page with
            {
                Sections =
                [
                    first with
                    {
                        Items = [.. first.Items!.Where(item => !ids.Contains(item.FieldKey)), .. items],
                    },
                    .. page.Sections.Skip(1),
                ],
            },
        };
        return BaseContext with { Pages = pages };
    }

    private static Context WithRuns(params RunOption[] runs) =>
        BaseContext with
        {
            Runs = runs.ToDictionary(run => run.Id),
        };

    // --- The form's rules on the server (9c, agreed 2026-11-24; refused with an error, agreed 2026-12-06) ---

    [Fact]
    public void APageTheRulesClose_IsRefused_WhenItSendsAValue()
    {
        // The junior page is only open to juniors. Empty and unticked inputs are what an open page sends too (the
        // plugin can leave inputs enabled on a hidden part), so they are skipped silently.
        var signup = SeededSignup();
        signup["junior"] = new JsonObject { ["junior:contact_name"] = "Kontakt Person" };
        var harmless = SeededSignup();
        harmless["junior"] = new JsonObject { ["junior:plus"] = "off", ["note:junior_comment"] = "" };

        var (refused, _) = Apply(signup, SeededContext());
        var (skipped, _) = Apply(harmless, SeededContext());

        AssertJson("""{"junior":[{"type":"page_disabled","info":"junior"}]}""", refused.Errors);
        Assert.Null(refused.Categories["junior"]);
        Assert.False(skipped.HasErrors, skipped.Errors.ToJsonString());
        Assert.Null(skipped.Categories["junior"]);
    }

    [Theory]
    [InlineData(Seventeen, "on", "input_disabled")]
    [InlineData(Seventeen, "off", null)]
    [InlineData(Eighteen, "on", null)]
    public void AnInputTheRulesClose_IsRefused_WhenItSendsAValue(string birthDate, string value, string? type)
    {
        // The sparkling wine is disabled under 18 (the item's display_logic)
        var signup = SeededSignup();
        signup["practical"]!["birthdate"] = birthDate;
        signup["extra"] = new JsonObject { ["misc:party1"] = value };

        var (outcome, _) = Apply(signup, SeededContext());

        Assert.Equal(Types(type), ErrorTypes(outcome, "extra"));
    }

    [Fact]
    public void AnInputInASectionTheRulesClose_IsRefused()
    {
        // The sleeping areas show once a night is ticked
        var signup = SeededSignup();
        signup["entry"]!.AsObject().Remove("sleeping:partout");

        var (outcome, participant) = Apply(signup, SeededContext());

        AssertJson("""{"entry":[{"type":"input_disabled","id":"sleeping_area:regular"}]}""", outcome.Errors);
        Assert.Empty(participant.SleepingAreas);
    }

    [Theory]
    [InlineData(Adult, 0, false, "option_disabled")]
    [InlineData(Child, 70, false, "option_disabled")]
    [InlineData(Child, 0, true, "late_selection_closed")]
    [InlineData(Child, 0, false, null)]
    public void AChoiceTheRulesClose_IsRefused(string birthDate, int juniors, bool late, string? type)
    {
        // B8: Juniordeltager is closed over 14, once the junior tickets and the reserve are gone (60 + 10), and in the
        // late signup by main_signup_only.options
        var signup = SeededSignup();
        signup["practical"]!["participant"] = "Juniordeltager";
        signup["practical"]!["birthdate"] = birthDate;
        var context = SeededContext(SeededValues(juniors: juniors)) with
        {
            IsLate = late,
            JuniorParticipantCount = juniors,
        };

        var (outcome, _) = Apply(signup, context);

        Assert.Equal(Types(type), ErrorTypes(outcome, "practical"));
        if (type != null)
        {
            Assert.Equal("Juniordeltager", (string?)Error(outcome, "practical", type)["value"]);
        }
    }

    [Theory]
    [InlineData("300", null)]
    [InlineData("0", null)]
    [InlineData("150", "wrong_enum")]
    [InlineData("1600", "wrong_enum")]
    [InlineData("300 kr.", "wrong_enum")]
    public void ASelect_SendsOneOfItsOptions_OrANumberOfItsRange(string amount, string? type)
    {
        // render.js: the options, then start to end by step (support: 0 to 1500 by 100)
        var signup = SeededSignup();
        signup["extra"] = new JsonObject { ["misc:extra_support"] = amount };

        var (outcome, _) = Apply(signup, SeededContext());

        Assert.Equal(Types(type), ErrorTypes(outcome, "extra"));
    }

    [Theory]
    [InlineData(87, false, null)]
    [InlineData(88, false, "input_disabled")]
    [InlineData(88, true, null)]
    public void FinancialSupport_ClosesAtTheCap_ExceptForWhoeverHasIt(int count, bool hadIt, string? type)
    {
        // B8: current_financial_support against max_financial_support (88); the item's own tick keeps it open
        var signup = SeededSignup();
        signup["food"] = new JsonObject { ["financial_struggle"] = "on", ["food:1"] = "101" };
        var context = SeededContext(SeededValues(financialSupport: count)) with
        {
            PreviouslyTicked = hadIt ? new HashSet<string> { "financial_struggle" } : new HashSet<string>(),
        };

        var (outcome, participant) = Apply(signup, context);

        Assert.Equal(Types(type), ErrorTypes(outcome, "food"));
        Assert.Equal(type == null, participant.FinancialSupport);
    }

    [Fact]
    public void AnOpenPageThatIsNotSent_IsCheckedAsEmpty()
    {
        // The plugin checks every page before it sends the signup; B9 isn't reported a second time
        var signup = SeededSignup();
        signup.Remove("welcome");

        var (outcome, _) = Apply(signup, SeededContext());

        AssertJson(
            """{"welcome":[{"type":"required","info":"welcome gdpr_accept","id":"gdpr_accept"}]}""",
            outcome.Errors
        );
    }

    [Theory]
    [InlineData("off", "required")]
    [InlineData("on", null)]
    public void AleaMembership_IsRequiredForOrganizers(string alea, string? type)
    {
        // misc:alea's required_if; a checkbox is filled when it is ticked
        var signup = SeededSignup();
        signup["practical"]!["participant"] = "Arrangør";
        signup["practical"]!["misc:alea"] = alea;
        signup["organizer"] = new JsonObject { ["work_area"] = "5" };
        signup.Remove("together");

        var (outcome, _) = Apply(signup, SeededContext());

        Assert.Equal(Types(type), ErrorTypes(outcome, "practical"));
        if (type != null)
        {
            Assert.Equal("misc:alea", (string?)Error(outcome, "practical", type)["id"]);
        }
    }

    [Theory]
    [InlineData("Test", null)]
    [InlineData("Anden", "match")]
    public void AnItemThatMustEqualAnother_IsCompared(string lastName, string? type)
    {
        var context = WithItems("practical", Item("efternavn", advanced: """{"equals": "fornavn"}"""));
        var signup = Valid();
        signup["practical"]!["efternavn"] = lastName;

        var (outcome, _) = Apply(signup, context);

        Assert.Equal(Types(type), ErrorTypes(outcome, "practical"));
    }

    [Fact]
    public void TwoTicksThatExcludeEachOther_AreAnErrorForBoth()
    {
        var signup = SeededSignup();
        signup["entry"]!["entry:1"] = "on";

        var (outcome, _) = Apply(signup, SeededContext());

        AssertJson(
            """
            [{"type":"excludes","id":"entry:partout","other":"entry:1"},
             {"type":"excludes","id":"entry:1","other":"entry:partout"}]
            """,
            outcome.Errors["entry"]
        );
    }

    [Fact]
    public void Excludes_OnlyWorksBetweenCheckboxes()
    {
        // The plugin's errors for a form that is set up wrong. A single id is read as a list of one (the plugin would
        // have read its letters).
        var context = WithItems(
            "entry",
            Item("misc:mattres", type: "checkbox", advanced: """{"excludes": "note:sleeping"}"""),
            Item("misc:alea", type: "checkbox", advanced: """{"excludes": ["misc:unknown"]}"""),
            Item("note:sleeping", advanced: """{"excludes": ["misc:alea"]}""")
        );
        var signup = Valid(
            "entry",
            new JsonObject
            {
                ["misc:mattres"] = "on",
                ["misc:alea"] = "on",
                ["note:sleeping"] = "x",
            }
        );

        var (outcome, _) = Apply(signup, context);

        AssertJson(
            """
            [{"type":"exclude_unsupported_other_type","id":"misc:mattres","other_id":"note:sleeping"},
             {"type":"exclude_unsupported_other_type","id":"misc:alea","other_id":"misc:unknown"},
             {"type":"exclude_unsupported_type","id":"note:sleeping","input_type":"text_input"}]
            """,
            outcome.Errors["entry"]
        );
    }

    [Fact]
    public void TheEntryPage_NeedsADay()
    {
        // require_one
        var signup = SeededSignup();
        signup["entry"] = new JsonObject { ["misc:ticket_fee"] = "on" };

        var (outcome, _) = Apply(signup, SeededContext());

        AssertJson("""{"entry":[{"type":"require_one","id":"entry","section":true}]}""", outcome.Errors);
    }

    [Theory]
    [InlineData(null, "require_one")]
    [InlineData("junior_gm", null)]
    public void WithAPartoutEntrance_OneOfTheTogetherDutiesIsRequired(string? tick, string? type)
    {
        // require_one_if
        var signup = SeededSignup();
        signup.Remove("together");
        if (tick != null)
        {
            signup["together"] = new JsonObject { [tick] = "on" };
        }

        var (outcome, _) = Apply(signup, SeededContext());

        Assert.Equal(Types(type), ErrorTypes(outcome, "together"));
    }

    [Fact]
    public void ATickThatIsNeverSent_CountsWhenWhatItShowsIsSent()
    {
        // use_nickname is no_submit; the nickname shows only once it is ticked
        var signup = SeededSignup();
        signup["practical"]!["nickname"] = "Testy";

        var (outcome, participant) = Apply(signup, SeededContext());

        Assert.False(outcome.HasErrors, outcome.Errors.ToJsonString());
        Assert.Equal("Testy", participant.Nickname);
    }

    [Theory]
    [InlineData("activity:1", "5", new string[0])]
    [InlineData("activity:1", "6", new string[0])]
    [InlineData(null, null, new[] { "missing_task" })]
    [InlineData("activity:1", "1", new[] { "missing_task" })]
    [InlineData("activity:2", "5", new[] { "no_game_masters", "missing_task" })]
    public void TheGameMasterDuty_NeedsAWishToRunAGame(string? key, string? value, string[] types)
    {
        // check_duties: gm_max shows that together:gm is ticked. B17: a wish that is refused doesn't count.
        var signup = SeededSignup();
        signup["together"] = new JsonObject { ["gm_max"] = "2" };
        if (key != null)
        {
            signup["activity"] = new JsonObject { [key] = value };
        }

        var (outcome, _) = Apply(signup, SeededContext());

        Assert.Equal(types, ErrorTypes(outcome, "activity"));
        if (types.Contains("missing_task"))
        {
            AssertJson(
                """{"type":"missing_task","id":"together:gm","category":"gm","module":"activities"}""",
                Error(outcome, "activity", "missing_task")
            );
        }
    }

    [Theory]
    [InlineData(ActivityType.BoardGame, null)]
    [InlineData(ActivityType.Scenario, "missing_task")]
    public void TheRulesGuideDuty_NeedsAWishToTeachABoardGame(ActivityType type, string? error)
    {
        var signup = SeededSignup();
        signup["together"] = new JsonObject { ["rules_guide_max"] = "1" };
        signup["activity"] = new JsonObject { ["activity:1"] = "5" };

        var (outcome, _) = Apply(signup, SeededContext() with { Runs = WithRuns(Run(1, 10, type: type)).Runs });

        Assert.Equal(Types(error), ErrorTypes(outcome, "activity"));
        if (error != null)
        {
            Assert.Equal("rules", (string?)Error(outcome, "activity", error)["category"]);
        }
    }

    [Theory]
    [InlineData("hero:2027-03-24-morning", "unknown_time")]
    [InlineData("hero:2027-03-29-evening", "unknown_day")]
    [InlineData("hero:2027-03-28-morning", null)]
    public void HeroAvailability_IsACellOfTheGrid(string cell, string? type)
    {
        // module_hero.js: five days from the convention's start, and no morning on the first day (skip 1)
        var signup = SeededSignup();
        signup["together"]![cell] = "on";

        var (outcome, _) = Apply(signup, SeededContext());

        Assert.Equal(Types(type), ErrorTypes(outcome, "together"));
    }

    [Fact]
    public void HeroHelp_NeedsTheMinimumOfCells()
    {
        var signup = SeededSignup();
        signup["together"]!.AsObject().Remove("hero:2027-03-27-evening");

        var (outcome, _) = Apply(signup, SeededContext());

        AssertJson("""{"together":[{"type":"min_selection","module":"hero"}]}""", outcome.Errors);
    }

    [Fact]
    public void ARunWithoutSignup_IsNotOffered()
    {
        var (outcome, _) = Apply(
            Activities(new JsonObject { ["activity:1"] = "1" }),
            WithRuns(Run(1, 10, canSignUp: false))
        );

        AssertJson("""[{"type":"input_disabled","id":"activity:1"}]""", outcome.Errors["activity"]);
        Assert.Empty(outcome.Plan.Wishes);
    }

    [Theory]
    [InlineData("entry:2", 2, null)]
    [InlineData("entry:2", 3, "input_disabled")]
    [InlineData("entry:partout", 5, null)]
    [InlineData("entry:partout", 6, "input_disabled")]
    public void ARun_IsOfferedOnTheDaysOfTheEntrance(string entrance, int day, string? type)
    {
        // day_filter; the plugin's days are Wednesday to Sunday
        var signup = Valid("activity", new JsonObject { ["activity:1"] = "1" });
        signup["entry"] = new JsonObject { [entrance] = "on" };

        var (outcome, _) = Apply(signup, WithRuns(Run(1, 10, day: day)));

        Assert.Equal(Types(type), ErrorTypes(outcome, "activity"));
    }

    // Saturday 27 March 2027 is day 4
    [Theory]
    [InlineData("Deltager", false, ActivityType.Junior, 4, 10, "input_disabled")]
    [InlineData("Juniordeltager", false, ActivityType.Junior, 4, 10, null)]
    [InlineData("Juniordeltager", false, ActivityType.Junior, 3, 10, "input_disabled")]
    [InlineData("Juniordeltager", false, ActivityType.Scenario, 4, 15, "input_disabled")]
    [InlineData("Juniordeltager", true, ActivityType.Scenario, 4, 12, "input_disabled")]
    [InlineData("Juniordeltager", true, ActivityType.Scenario, 4, 15, null)]
    public void TheRunsOffered_DependOnJuniorAndJuniorPlus(
        string category,
        bool plus,
        ActivityType type,
        int day,
        int startHour,
        string? error
    )
    {
        // participant_filter: a junior only has junior activities, on Saturday; with junior plus the other activities
        // too, but not one that overlaps a junior run that day. No one else has junior activities.
        var context = WithRuns(
            Run(1, 10, type: type, day: day, startHour: startHour),
            Run(2, 11, type: ActivityType.Junior, day: 4, startHour: 10)
        );
        var signup = Activities(new JsonObject { ["activity:1"] = "1" }, category, Child);
        if (plus)
        {
            signup["junior"] = new JsonObject { ["junior:plus"] = "on" };
        }

        var (outcome, _) = Apply(signup, context);

        Assert.Equal(Types(error), ErrorTypes(outcome, "activity"));
    }

    [Theory]
    [InlineData(0, false, null)] // Friday 01:00 local is still Thursday's convention day.
    [InlineData(5, false, "continuation_attendance")]
    [InlineData(5, true, null)]
    public void AContinuationRequiresItsOwnConventionDayAttendance(int fridayHourUtc, bool partout, string? error)
    {
        var main = Run(1, 10, day: 2, startHour: 10);
        var friday = Start.AddDays(2).ToDateTime(new TimeOnly(fridayHourUtc, 0), DateTimeKind.Utc);
        var run = main with { AdditionalBlocks = [new(friday, friday.AddHours(1))] };
        var signup = Activities(new JsonObject { ["activity:1"] = "2" });
        if (!partout) signup["entry"] = new JsonObject { ["entry:2"] = "on" };

        var (outcome, _) = Apply(signup, WithRuns(run) with { ActivityDayCutoff = 4 });

        Assert.Equal(Types(error), ErrorTypes(outcome, "activity"));
        if (error is null)
        {
            var wish = Assert.Single(outcome.Plan.Wishes);
            Assert.Equal((run.Id, RunSeatRole.Player, 2), (wish.ScheduleId, wish.Role, wish.Priority));
        }
        else Assert.Equal("2027-03-26", (string?)Error(outcome, "activity", error)["day"]);
    }

    [Theory]
    [InlineData(false, "junior_continuation_overlap")]
    [InlineData(true, "junior_continuation_overlap")]
    public void JuniorPlusCannotSelectAnOrdinaryGameThatOverlapsALaterBlockOnAnotherDay(bool juniorHasContinuation, string error)
    {
        var ordinary = Run(1, 10, day: juniorHasContinuation ? 4 : 3, startHour: 10);
        var junior = Run(2, 11, type: ActivityType.Junior, day: juniorHasContinuation ? 3 : 4, startHour: 10);
        if (juniorHasContinuation)
            junior = junior with { AdditionalBlocks = [new(junior.StartsAt.AddDays(1), junior.EndsAt.AddDays(1))] };
        else
            ordinary = ordinary with { AdditionalBlocks = [new(ordinary.StartsAt.AddDays(1), ordinary.EndsAt.AddDays(1))] };
        var signup = Activities(new JsonObject { ["activity:1"] = "1" }, "Juniordeltager", Child);
        signup["junior"] = new JsonObject { ["junior:plus"] = "on" };

        var (outcome, _) = Apply(signup, WithRuns(ordinary, junior));

        Assert.Equal(Types(error), ErrorTypes(outcome, "activity"));
        Assert.Empty(outcome.Plan.Wishes);
    }

    [Theory]
    [InlineData(10, "designer_own_game")]
    [InlineData(null, null)]
    public void ADesigner_CannotWishTheirHistoricallyRecordedOwnBoardGame(int? historicalGameId, string? type)
    {
        var signup = Activities(new JsonObject { ["activity:1"] = "1" }, "Arrangør");
        signup["practical"]!["game_id"] = "99";
        var participant = new Participant { GameActivityId = historicalGameId };

        var outcome = SignupEngine.Apply(signup, WithRuns(Run(1, 10, type: ActivityType.BoardGame)), participant);

        Assert.Equal(Types(type), ErrorTypes(outcome, "activity"));
    }

    [Theory]
    [InlineData("1", "game_masters_only")]
    [InlineData("6", "game_masters_only")]
    [InlineData("5", null)]
    public void AnActivityWithoutPlayers_OnlyTakesGameMasters(string value, string? type)
    {
        var context = WithRuns(Run(1, 10, maxSignups: 0, playersPerTeam: 0));

        var (outcome, _) = Apply(Activities(new JsonObject { ["activity:1"] = value }), context);

        Assert.Equal(Types(type), ErrorTypes(outcome, "activity"));
    }

    [Theory]
    [InlineData(Child, "game_master_age")]
    [InlineData(Adult, null)]
    public void AGameMaster_IsAtLeastAgeKid(string birthDate, string? type)
    {
        var (outcome, _) = Apply(Activities(new JsonObject { ["activity:1"] = "5" }, birthDate: birthDate));

        Assert.Equal(Types(type), ErrorTypes(outcome, "activity"));
        if (type != null)
        {
            AssertJson(
                """[{"type":"game_master_age","id":"activity:1","activity":10,"module":"activities","min_age":15}]""",
                outcome.Errors["activity"]
            );
        }
    }

    [Theory]
    [InlineData("en", null, "game_master_language")]
    [InlineData("en", "activity_language:dansk", null)]
    [InlineData("da", null, null)]
    public void AGameMaster_SpeaksTheGameMasterLanguage(string mainLanguage, string? ticked, string? type)
    {
        // check_gm: the main language, or a ticked activity language
        var items = new JsonObject { ["activity:1"] = "5" };
        if (ticked != null)
        {
            items[ticked] = "on";
        }
        var signup = Activities(items);
        signup["practical"]!["main_lang"] = mainLanguage;

        var (outcome, _) = Apply(signup, WithRuns(Run(1, 10, gameMasterLanguage: ActivityLanguage.Danish)));

        Assert.Equal(Types(type), ErrorTypes(outcome, "activity"));
    }

    [Theory]
    [InlineData("1", "1", 12, "exclusive_overlap")]
    [InlineData("6", "1", 12, "exclusive_overlap")]
    [InlineData("2", "2", 12, "exclusive_overlap")]
    [InlineData("1", "2", 12, null)]
    [InlineData("3", "3", 12, null)]
    [InlineData("1", "1", 14, null)]
    public void OverlappingTimeExclusiveRuns_CannotHaveTheSameFirstOrSecondPriority(
        string first,
        string second,
        int secondStart,
        string? type
    )
    {
        // choice_click: game master and 1st priority (6) counts as 1st; a run that starts as the other ends doesn't
        // overlap it
        var context = WithRuns(
            Run(1, 10, exclusive: true, startHour: 10),
            Run(2, 11, exclusive: true, startHour: secondStart)
        );

        var (outcome, _) = Apply(
            Activities(new JsonObject { ["activity:1"] = first, ["activity:2"] = second }),
            context
        );

        Assert.Equal(Types(type), ErrorTypes(outcome, "activity"));
        if (type != null)
        {
            Assert.Equal("activity:1", (string?)Error(outcome, "activity", type)["other"]);
        }
    }

    [Theory]
    [InlineData(12, null)]
    [InlineData(15, "exclusive_overlap")]
    public void SeveralPlayBlocksKeepTheirGapFreeButCheckTheContinuation(int secondStart, string? error)
    {
        var main = Run(1, 10, exclusive: true, startHour: 9);
        main = main with
        {
            EndsAt = main.StartsAt.AddHours(2),
            AdditionalBlocks = [new(main.StartsAt.AddHours(5), main.StartsAt.AddHours(7))],
        };
        var other = Run(2, 11, exclusive: true, startHour: secondStart);
        other = other with { EndsAt = other.StartsAt.AddHours(1) };

        var (outcome, _) = Apply(
            Activities(new JsonObject { ["activity:1"] = "1", ["activity:2"] = "1" }),
            WithRuns(main, other));

        Assert.Equal(Types(error), ErrorTypes(outcome, "activity"));
    }

    [Theory]
    [InlineData(1, "missing_junior")]
    [InlineData(2, null)]
    public void AJunior_WishesTheMinimumOfJuniorActivities(int wishes, string? type)
    {
        // check_junior: junior_min
        var context = WithRuns(
            Run(1, 10, type: ActivityType.Junior, day: 4),
            Run(2, 11, type: ActivityType.Junior, day: 4, startHour: 15)
        ) with
        {
            JuniorMinimum = 2,
        };
        var items = new JsonObject { ["activity:1"] = "1" };
        if (wishes == 2)
        {
            items["activity:2"] = "2";
        }

        var (outcome, _) = Apply(Activities(items, "Juniordeltager", Child), context);

        Assert.Equal(Types(type), ErrorTypes(outcome, "activity"));
        if (type is not null)
        {
            AssertJson(
                """[{"type":"missing_junior","module":"activities","minimum":2,"accepted":1}]""",
                outcome.Errors["activity"]
            );
        }
    }

    [Theory]
    [InlineData(false, "activity:1", "input_disabled")]
    [InlineData(true, "activity:1", null)]
    [InlineData(true, "activity:2", "age_min")]
    [InlineData(false, "activity-group:100", "age_min")]
    [InlineData(true, "activity-group:100", "age_min")]
    [InlineData(false, "activity-group:101", null)]
    [InlineData(true, "activity-group:101", null)]
    public void JuniorPlusOffersOnlyAgeEligibleActivitiesButDoesNotBlockAgainstAnIneligibleGroup(bool plus, string key, string? error)
    {
        var ordinary = Run(1, 10, day: 4, startHour: 10);
        var restricted = Run(2, 11, day: 4, startHour: 15, hours: 2, minAge: 13);
        var junior = Run(3, 12, type: ActivityType.Junior, day: 4, startHour: 10, minAge: 13) with { JuniorSignupGroupId = 100 };
        var eligible = Run(4, 13, type: ActivityType.Junior, day: 4, startHour: 18, minAge: 10) with { JuniorSignupGroupId = 101 };
        var context = WithRuns(ordinary, restricted, junior, eligible) with
        {
            JuniorGroups = new Dictionary<int, JuniorGroupOption>
            {
                [100] = new(100, 12, junior.Day, 0, 0, [junior]),
                [101] = new(101, 13, eligible.Day, 0, 0, [eligible]),
            },
        };
        var signup = Activities(new JsonObject { [key] = "1" }, "Juniordeltager", "2014-11-09");
        if (plus) signup["junior"] = new JsonObject { ["junior:plus"] = "on" };
        var (outcome, _) = Apply(signup, context);
        Assert.Equal(Types(error), ErrorTypes(outcome, "activity"));
        Assert.Equal(error is null ? 1 : 0, outcome.Plan.Wishes.Count + outcome.Plan.JuniorGroupWishes.Count);
    }

    [Theory]
    [InlineData(false, "activity:1", "input_disabled")]
    [InlineData(true, "activity:1", null)]
    [InlineData(true, "activity:2", "age_max")]
    [InlineData(false, "activity-group:100", "age_max")]
    [InlineData(true, "activity-group:100", "age_max")]
    [InlineData(true, "activity-group:101", null)]
    public void JuniorPlusExcludesAboveMaximumButCanChooseUnrestrictedOverlappingRun(bool plus, string key, string? error)
    {
        var ordinary = Run(1, 10, day: 4, startHour: 10);
        var restricted = Run(2, 11, day: 4, startHour: 15, hours: 2) with { MaxAge = 11 };
        var junior = Run(3, 12, type: ActivityType.Junior, day: 4, startHour: 10) with { JuniorSignupGroupId = 100, MaxAge = 11 };
        var eligible = Run(4, 13, type: ActivityType.Junior, day: 4, startHour: 18, minAge: 10) with { JuniorSignupGroupId = 101, MaxAge = 12 };
        var context = WithRuns(ordinary, restricted, junior, eligible) with
        {
            JuniorGroups = new Dictionary<int, JuniorGroupOption>
            {
                [100] = new(100, 12, junior.Day, 0, 0, [junior]),
                [101] = new(101, 13, eligible.Day, 0, 0, [eligible]),
            },
        };
        var signup = Activities(new JsonObject { [key] = "1" }, "Juniordeltager", "2014-11-09");
        if (plus) signup["junior"] = new JsonObject { ["junior:plus"] = "on" };
        var (outcome, _) = Apply(signup, context);
        Assert.Equal(Types(error), ErrorTypes(outcome, "activity"));
        Assert.Equal(error is null ? 1 : 0, outcome.Plan.Wishes.Count + outcome.Plan.JuniorGroupWishes.Count);
    }

    [Theory]
    [InlineData(true, "Juniordeltager", true, 8, null)] // only age-ineligible 07–09 overlaps
    [InlineData(true, "Juniordeltager", true, 10, "input_disabled")] // actual first team
    [InlineData(true, "Juniordeltager", true, 12, "input_disabled")] // between arbitrary 09–11 and 16–18
    [InlineData(true, "Juniordeltager", true, 15, "input_disabled")] // same logical group, no fake reservation
    [InlineData(true, "Juniordeltager", true, 18, null)] // exact end, no overlap
    [InlineData(false, "Juniordeltager", true, 12, "input_disabled")] // two different Junior games
    [InlineData(false, "Juniordeltager", false, 18, "input_disabled")] // Junior only
    [InlineData(true, "Deltager", false, 12, null)] // ordinary participants unchanged
    public void JuniorPlusOrdinaryChoicesKeepTheEntireRelevantJuniorProgrammeFree(
        bool shared, string category, bool plus, int hour, string? error)
    {
        var ordinary = Run(1, 10, day: 4, startHour: hour, hours: 1);
        var morning = Run(2, 11, type: ActivityType.Junior, day: 4, startHour: 9, hours: 2, minAge: 12);
        var evening = Run(3, shared ? 11 : 12, type: ActivityType.Junior, day: 4, startHour: 16, hours: 2, minAge: 12);
        var excluded = Run(4, 13, type: ActivityType.Junior, day: 4, startHour: 7, hours: 2, minAge: 13);
        if (shared)
        {
            morning = morning with { JuniorSignupGroupId = 100 };
            evening = evening with { JuniorSignupGroupId = 100 };
        }
        var context = WithRuns(ordinary, morning, evening, excluded) with
        {
            JuniorGroups = shared
                ? new Dictionary<int, JuniorGroupOption> { [100] = new(100, 11, morning.Day, 12, 0, [morning, evening], CapacityDerived: true) }
                : new Dictionary<int, JuniorGroupOption>(),
        };
        var signup = Activities(new JsonObject { ["activity:1"] = "1" }, category, category == "Juniordeltager" ? "2014-11-09" : Adult);
        if (plus) signup["junior"] = new JsonObject { ["junior:plus"] = "on" };
        var (outcome, _) = Apply(signup, context);
        Assert.Equal(Types(error), ErrorTypes(outcome, "activity"));
        Assert.Equal(error is null ? 1 : 0, outcome.Plan.Wishes.Count);
    }

    [Fact]
    public void PreviouslyChosenOrdinaryGapRequiresExplicitReviewDuringJuniorPlusConversion()
    {
        var ordinary = Run(1, 10, day: 4, startHour: 12, hours: 1);
        var morning = Run(2, 11, type: ActivityType.Junior, day: 4, startHour: 9, hours: 2);
        var afternoon = Run(3, 12, type: ActivityType.Junior, day: 4, startHour: 16, hours: 2);
        var context = WithRuns(ordinary, morning, afternoon) with
        {
            PreviousValues = new Dictionary<string, string> { ["participant"] = "Deltager", ["activity:1"] = "1" },
        };
        var participant = new Participant { Id = 42, CategoryId = ParticipantCategory.ParticipantId, AmountPaid = 100 };
        var signup = Activities(new JsonObject { ["activity:1"] = "1" }, "Juniordeltager", "2014-11-09");
        signup["junior"] = new JsonObject { ["junior:plus"] = "on" };
        var outcome = SignupEngine.Apply(signup, context, participant);
        Assert.True(outcome.HasErrors);
        Assert.Equal("activity:1", (string?)Error(outcome, "activity", "input_disabled")["id"]);
        Assert.Equal("1", context.PreviousValues["activity:1"]);
        Assert.Equal(100m, participant.AmountPaid);
    }

    [Fact]
    public void JuniorPlusDoesNotConnectJuniorProgrammeEnvelopesOnDifferentConventionDays()
    {
        var ordinary = Run(1, 10, day: 4, startHour: 12, hours: 1);
        var saturday = Run(2, 11, type: ActivityType.Junior, day: 4, startHour: 9, hours: 2);
        var sunday = Run(3, 12, type: ActivityType.Junior, day: 5, startHour: 16, hours: 2);
        var signup = Activities(new JsonObject { ["activity:1"] = "1" }, "Juniordeltager", "2014-11-09");
        signup["junior"] = new JsonObject { ["junior:plus"] = "on" };
        var (outcome, _) = Apply(signup, WithRuns(ordinary, saturday, sunday));
        Assert.Empty(ErrorTypes(outcome, "activity"));
        Assert.Single(outcome.Plan.Wishes);
    }

    [Fact]
    public void JuniorPlusProgrammeIncludesTheDayWhereAnActualJuniorWindowCrossesCutoff()
    {
        var ordinary = Run(1, 10, day: 4, startHour: 12, hours: 1);
        var overnight = Run(2, 11, type: ActivityType.Junior, day: 3, startHour: 23, hours: 6);
        var afternoon = Run(3, 12, type: ActivityType.Junior, day: 4, startHour: 16, hours: 2);
        var signup = Activities(new JsonObject { ["activity:1"] = "1" }, "Juniordeltager", "2014-11-09");
        signup["junior"] = new JsonObject { ["junior:plus"] = "on" };
        var (outcome, _) = Apply(signup, WithRuns(ordinary, overnight, afternoon) with { ActivityDayCutoff = 4 });
        Assert.Equal(Types("input_disabled"), ErrorTypes(outcome, "activity"));
        Assert.Empty(outcome.Plan.Wishes);
    }

    [Theory]
    [InlineData(0, 0, false, "1", "full_run")]
    [InlineData(6, 6, false, "1", "full_run")]
    [InlineData(6, 6, true, "2", null)]
    [InlineData(6, 7, true, "2", null)]
    [InlineData(6, 6, true, "6", "full_run")]
    [InlineData(6, 5, false, "1", null)]
    public void AutomaticJuniorCapacityRejectsNewWishesButPreservesPreviouslySavedPlayer(int capacity, int wishes, bool previous, string choice, string? error)
    {
        var run = Run(1, 10, type: ActivityType.Junior, day: 4) with { JuniorSignupGroupId = 100 };
        var context = WithRuns(run) with
        {
            PreviousValues = previous ? new Dictionary<string, string> { ["activity-group:100"] = "1" } : new Dictionary<string, string>(),
            JuniorGroups = new Dictionary<int, JuniorGroupOption> { [100] = new(100, 10, run.Day, capacity, wishes, [run], CapacityDerived: true) },
        };
        var (outcome, _) = Apply(Activities(new JsonObject { ["activity-group:100"] = choice }, "Juniordeltager", Child), context);
        Assert.Equal(Types(error), ErrorTypes(outcome, "activity"));
        Assert.Equal(error is null ? 1 : 0, outcome.Plan.JuniorGroupWishes.Count);
    }

    [Fact]
    public void JuniorDayGroupCountsAndChargesOnceWithoutChoosingPhysicalRun()
    {
        var morning = Run(1, 10, type: ActivityType.Junior, day: 4, startHour: 10) with { JuniorSignupGroupId = 100, IsTimeExclusive = true };
        var afternoon = Run(2, 10, type: ActivityType.Junior, day: 4, startHour: 15) with { JuniorSignupGroupId = 100, IsTimeExclusive = true };
        var other = Run(3, 11, type: ActivityType.Junior, day: 4, startHour: 10) with { JuniorSignupGroupId = 101, IsTimeExclusive = true };
        var context = WithRuns(morning, afternoon, other) with
        {
            JuniorMinimum = 2,
            JuniorGroups = new Dictionary<int, JuniorGroupOption>
            {
                [100] = new(100, 10, morning.Day, 0, 0, [morning, afternoon]),
                [101] = new(101, 11, other.Day, 0, 0, [other]),
            },
        };
        var signup = Activities(new JsonObject { ["activity-group:100"] = "1" }, "Juniordeltager", Child);
        var (single, _) = Apply(signup, context);
        Assert.Equal(["missing_junior"], ErrorTypes(single, "activity"));
        Assert.Equal(1, Error(single, "activity", "missing_junior")["accepted"]!.GetValue<int>());
        Assert.Equal(new JuniorGroupWish(100, RunSeatRole.Player, 1), Assert.Single(single.Plan.JuniorGroupWishes));
        Assert.Empty(single.Plan.Wishes);
        Assert.Equal(morning.Price, Number(Line(single, "activity", "activity-group:100")["price"]));

        // The two groups have overlapping possible runs, not fixed allocated time intervals.
        signup["activity"]!["activity-group:101"] = "1";
        var (both, _) = Apply(signup, context);
        Assert.Empty(ErrorTypes(both, "activity"));
        Assert.Equal(2, both.Plan.JuniorGroupWishes.Count);
        Assert.Empty(both.Plan.Wishes);
        signup["activity"]!["activity:2"] = "2";
        var (forged, _) = Apply(signup, context);
        Assert.Equal(["grouped_run"], ErrorTypes(forged, "activity"));
        Assert.Empty(forged.Plan.Wishes);
        Assert.Equal(2, forged.Plan.JuniorGroupWishes.Count);
    }

    [Theory]
    [InlineData(null, "junior_group_assigned")]
    [InlineData("2", null)]
    public void AssignedJuniorGroupOnlyAllowsPriorityChange(string? choice, string? error)
    {
        var run = Run(1, 10, type: ActivityType.Junior, day: 4) with { JuniorSignupGroupId = 100 };
        var context = WithRuns(run) with
        {
            PreviousValues = new Dictionary<string, string> { ["activity-group:100"] = "1" },
            JuniorGroups = new Dictionary<int, JuniorGroupOption> { [100] = new(100, 10, run.Day, 0, 0, [run], true) },
        };
        var items = new JsonObject();
        if (choice is not null) items["activity-group:100"] = choice;
        var (outcome, _) = Apply(Activities(items, "Juniordeltager", Child), context);
        Assert.Equal(Types(error), ErrorTypes(outcome, "activity"));
        if (error is null) Assert.Equal(new JuniorGroupWish(100, RunSeatRole.Player, 2), Assert.Single(outcome.Plan.JuniorGroupWishes));
    }

    [Theory]
    [InlineData("Deltager", Child, 0, "input_disabled")]
    [InlineData("Juniordeltager", Child, 1, "full_run")]
    [InlineData("Juniordeltager", Child, 0, null)]
    public void JuniorGroupPreservesCategoryAndSharedCapacity(string category, string birthDate, int used, string? error)
    {
        var run = Run(1, 10, type: ActivityType.Junior, day: 4) with { JuniorSignupGroupId = 100 };
        var context = WithRuns(run) with
        {
            JuniorGroups = new Dictionary<int, JuniorGroupOption> { [100] = new(100, 10, run.Day, 1, used, [run]) },
        };
        var (outcome, _) = Apply(Activities(new JsonObject { ["activity-group:100"] = "1" }, category, birthDate), context);
        Assert.Equal(Types(error), ErrorTypes(outcome, "activity"));
        Assert.Empty(outcome.Plan.Wishes);
        Assert.Equal(error is null ? 1 : 0, outcome.Plan.JuniorGroupWishes.Count);
    }

    [Theory]
    [InlineData("Arrangør", false, "required_wear")]
    [InlineData("Arrangør", true, null)]
    [InlineData("Deltager", false, null)]
    public void RequiredWear_MustBeOrdered_WhenItHasAPrice(string category, bool order, string? type)
    {
        // Wear type 2 only has an organizer price
        var context = BaseContext with
        {
            Wear = new Dictionary<int, WearOption>(BaseContext.Wear)
            {
                [2] = BaseContext.Wear[2] with { IsRequired = true },
            },
        };
        var signup = order ? Wear(category, WearOrder(2, 1)) : Valid(category);

        var (outcome, _) = Apply(signup, context);

        Assert.Equal(Types(type), ErrorTypes(outcome, "wear"));
        if (type != null)
        {
            AssertJson("""[{"type":"required_wear","module":"wear","wear_id":2}]""", outcome.Errors["wear"]);
        }
    }

    [Fact]
    public void TheAmountsOfAWearType_AddUpToItsMaximum()
    {
        // add_wear_order: max_order is for the wear type, not for each order
        var (outcome, _) = Apply(Wear("Arrangør", WearOrder(2, 2), WearOrder(2, 1)));

        AssertJson(
            """[{"type":"wear_order_range","amount":3,"max_order":2,"wear_id":2,"module":"wear"}]""",
            outcome.Errors["wear"]
        );
    }

    // --- The plugin's JavaScript semantics (SignupDisplayLogic) ---

    // A value from JSON, or undefined
    private static JsValue Js(string json) => json == "undefined" ? JsValue.Undefined : JsValue.From(Rules(json));

    private static JsonElement Rules(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Theory]
    [InlineData("\"1\"", "1", true)]
    [InlineData("true", "1", true)]
    [InlineData("true", "\"1\"", true)]
    [InlineData("\"true\"", "true", false)]
    [InlineData("null", "undefined", true)]
    [InlineData("null", "0", false)]
    [InlineData("\"\"", "0", true)]
    [InlineData("\" \"", "false", true)]
    [InlineData("\"0x10\"", "16", true)]
    [InlineData("\"a\"", "\"a\"", true)]
    [InlineData("\"a\"", "\"A\"", false)]
    [InlineData("undefined", "\"\"", false)]
    [InlineData("{}", "{}", false)]
    public void LooseEquals_IsJavaScriptsDoubleEquals(string a, string b, bool equal)
    {
        Assert.Equal(equal, JsValue.LooseEquals(Js(a), Js(b)));
        Assert.Equal(equal, JsValue.LooseEquals(Js(b), Js(a)));
    }

    [Theory]
    [InlineData("\"10\"", "\"9\"", -1)]
    [InlineData("\"10\"", "9", 1)]
    [InlineData("17", "\"15\"", 1)]
    [InlineData("null", "0", 0)]
    [InlineData("\"\"", "0", 0)]
    [InlineData("\"abc\"", "1", null)]
    [InlineData("undefined", "0", null)]
    public void Compare_IsJavaScriptsRelationalComparison(string a, string b, int? sign)
    {
        // Two texts compare as texts, anything else as numbers; NaN makes every comparison false
        Assert.Equal(sign, JsValue.Compare(Js(a), Js(b)) is { } order ? Math.Sign(order) : null);
    }

    [Theory]
    [InlineData("\"\"", false)]
    [InlineData("\"0\"", true)]
    [InlineData("0", false)]
    [InlineData("\"required\"", true)]
    [InlineData("null", false)]
    [InlineData("undefined", false)]
    [InlineData("false", false)]
    [InlineData("{}", true)]
    public void IsTruthy_IsJavaScriptsTruthiness(string value, bool truthy)
    {
        Assert.Equal(truthy, Js(value).IsTruthy);
    }

    private sealed class FakeForm : SignupDisplayLogic.IForm
    {
        public Dictionary<string, string> Values { get; init; } = [];
        public HashSet<string> Before { get; init; } = [];
        public JsonObject Settings { get; init; } = [];
        public int Age { get; init; }

        public JsValue ValueOf(string inputId) =>
            Values.TryGetValue(inputId, out var value) ? JsValue.Of(value) : JsValue.Undefined;

        public bool IsTicked(string inputId) => Values.GetValueOrDefault(inputId) == "on";

        public bool WasTicked(string inputId) => Before.Contains(inputId);

        public JsValue Config(string key) =>
            Settings.TryGetPropertyValue(key, out var value) ? JsValue.From(value) : JsValue.Undefined;
    }

    private const string ShownForA = """
        [{"type": "default", "status": "hidden"},
         {"type": "field_compare", "input": "x", "compare": "equals", "value": "a", "status": "normal"}]
        """;

    [Theory]
    [InlineData(ShownForA, "a", "\"normal\"")]
    [InlineData(ShownForA, "b", "\"hidden\"")]
    // The last rule that matches decides
    [InlineData(
        """
        [{"type": "field_compare", "input": "x", "compare": "equals", "value": "a", "status": "disabled"},
         {"type": "field_compare", "input": "x", "compare": "not_equals", "value": "b", "status": "hidden"}]
        """,
        "a",
        "\"hidden\""
    )]
    // Without a comparison, or with one it doesn't know, the plugin's check_rule returns null
    [InlineData("""[{"type": "field_compare", "input": "x", "value": "a", "status": "hidden"}]""", "a", "null")]
    [InlineData(
        """[{"type": "field_compare", "input": "x", "compare": "like", "value": "a", "status": "hidden"}]""",
        "a",
        "null"
    )]
    // A type it doesn't know compares undefined
    [InlineData("""[{"type": "weather", "compare": "equals", "value": null, "status": "hidden"}]""", "a", "\"hidden\"")]
    // A single rule (required_if), and a rule without a status gives true
    [InlineData("""{"type": "field_compare", "input": "x", "compare": "equals", "value": "a"}""", "a", "true")]
    public void Evaluate_AppliesTheRulesInOrder(string rules, string x, string expected)
    {
        var form = new FakeForm { Values = new() { ["x"] = x } };

        var status = SignupDisplayLogic.Evaluate(Rules(rules), Js("\"normal\""), form);

        Assert.Equal(Js(expected), status);
    }

    [Theory]
    [InlineData(87, "\"normal\"")]
    [InlineData(88, "\"disabled\"")]
    public void ARuleValue_MayBeAConfigValue(int current, string expected)
    {
        // financial_struggle's cap: "config.max" is the config's max; the number and the text compare as numbers
        var form = new FakeForm
        {
            Settings = new() { ["current"] = current, ["max"] = "88" },
        };
        var rules = Rules(
            """
            [{"type": "config", "config": "current", "compare": "greater_equal", "value": "config.max",
              "status": "disabled"}]
            """
        );

        Assert.Equal(Js(expected), SignupDisplayLogic.Evaluate(rules, Js("\"normal\""), form));
    }

    [Theory]
    [InlineData(14, "\"disabled\"")]
    [InlineData(15, "\"normal\"")]
    public void AnAgeRule_ComparesTheAgeAtTheConventionsStart(int age, string expected)
    {
        var form = new FakeForm
        {
            Age = age,
            Settings = new() { ["age_kid"] = "15" },
        };
        var rules = Rules("""[{"type": "age", "compare": "less", "value": "config.age_kid", "status": "disabled"}]""");

        Assert.Equal(Js(expected), SignupDisplayLogic.Evaluate(rules, Js("\"normal\""), form));
    }

    [Theory]
    [InlineData(null, false, "\"normal\"")]
    [InlineData("own", false, "\"disabled\"")]
    [InlineData("own", true, "\"normal\"")]
    public void ACheckboxRuleOnTheItemItself_AsksWhetherItWasTickedBefore(string? ownId, bool before, string expected)
    {
        // The caps: "checkbox <itself> → normal" keeps the choice open for whoever had it, not for a new tick
        var form = new FakeForm
        {
            Values = new() { ["own"] = "on" },
            Before = before ? ["own"] : [],
        };
        var rules = Rules(
            """[{"type": "default", "status": "disabled"}, {"type": "checkbox", "input": "own", "status": "normal"}]"""
        );

        Assert.Equal(Js(expected), SignupDisplayLogic.Evaluate(rules, Js("\"normal\""), form, ownId));
    }

    // --- PHP semantics ---

    [Theory]
    [InlineData("0", true)]
    [InlineData("0.0", true)]
    [InlineData(" 0", true)]
    [InlineData("00", true)]
    [InlineData("-0", true)]
    [InlineData(".0", true)]
    [InlineData("", false)]
    [InlineData("1", false)]
    [InlineData("a", false)]
    [InlineData("0x0", false)]
    public void IsLooseZero_IsPhp8sEqualsZero(string text, bool isZero)
    {
        Assert.Equal(isZero, IsLooseZero(text));
    }

    [Theory]
    [InlineData("350", 350)]
    [InlineData("100 kr.", 100)]
    [InlineData("  42abc", 42)]
    [InlineData("+7", 7)]
    [InlineData("-5", -5)]
    [InlineData("abc", 0)]
    [InlineData("", 0)]
    [InlineData("99999999999", int.MaxValue)]
    public void PhpIntval_ReadsTheWholeNumberAtTheStart(string text, int number)
    {
        Assert.Equal(number, PhpIntval(text));
    }

    [Fact]
    public void TextOf_IsAStringOrANumbersText()
    {
        Assert.Equal("on", TextOf(JsonValue.Create("on")));
        Assert.Equal("12", TextOf(JsonValue.Create(12)));
        Assert.Equal("1.5", TextOf(JsonNode.Parse("1.5")));
        Assert.Null(TextOf(JsonValue.Create(true)));
        Assert.Null(TextOf(new JsonObject()));
        Assert.Null(TextOf(null));
    }

    // --- An edit of a signup (9d, agreed 2026-12-07) ---

    // GRATIST Partout: a type the staff give, which the signup doesn't offer
    private static readonly TicketOption StaffPartout = Ticket(30, 0, TicketKind.Entrance) with
    {
        IsOfferedInSignup = false,
    };

    private static readonly TicketOption BankFee = Ticket(31, 20, TicketKind.BankFee);

    [Fact]
    public void AnEdit_UsesTheStaffGivenTicket_ForItsTick()
    {
        // The signup doesn't sell a second entrance to whoever has GRATIST Partout; the tick costs what that type costs
        var signup = Valid("entry", new JsonObject { ["entry:partout"] = "on" });

        var (outcome, _) = Apply(signup, BaseContext with { OwnTickets = [StaffPartout] });

        Assert.False(outcome.HasErrors, outcome.Errors.ToJsonString());
        Assert.Equal([30], outcome.Plan.TicketTypeIds);
        Assert.Empty(outcome.Plan.KeptTicketTypeIds);
        Assert.Equal(0, Number(Line(outcome, "entry", "entry:partout")["price"]));
        Assert.Equal(0, outcome.Total);
    }

    [Fact]
    public void AnEdit_KeepsStaffGivenTickets_AndTheBankFee_WhenTheirTickIsntSent()
    {
        // The previous system kept only the bank fee (its id 37); the entrance the signup sold is replaced by what is sent now
        var signup = Valid("entry", new JsonObject { ["entry:1"] = "on" });
        var own = new[] { StaffPartout, BankFee, TicketType(1) };

        var (outcome, _) = Apply(signup, BaseContext with { OwnTickets = own });

        Assert.Equal([6], outcome.Plan.TicketTypeIds);
        Assert.Equal([30, 31], outcome.Plan.KeptTicketTypeIds);
        Assert.Equal(120, outcome.Total);
    }

    [Fact]
    public void AKeptStaffGivenTicket_IsInTheBreakdownAndTheTotal()
    {
        // The user, 2026-12-07: last on the page of its tick, or the entry page when it has none. The bank fee and the
        // other kept tickets stay out, as in the previous system.
        var party = Ticket(32, 75, TicketKind.Party) with
        {
            IsOfferedInSignup = false,
            Name = "Ottofest (personale)",
        };
        var extra = Ticket(33, 50, TicketKind.Other) with { IsOfferedInSignup = false, Name = "Ekstra" };
        var junior = Ticket(34, 30, TicketKind.Junior) with { IsOfferedInSignup = false, Name = "Junior (personale)" };
        var signup = Valid("entry", new JsonObject { ["entry:1"] = "on" });

        var (outcome, _) = Apply(signup, BaseContext with { OwnTickets = [junior, extra, party, BankFee] });

        Assert.False(outcome.HasErrors, outcome.Errors.ToJsonString());
        Assert.Equal([31, 32, 33, 34], outcome.Plan.KeptTicketTypeIds);
        Assert.Equal(["entry:1", "staff_ticket", "staff_ticket", "sub_total"], LineKeys(outcome, "entry"));
        AssertJson(
            """
            [
              {"key":"entry:1","value":"on","price":120},
              {"key":"staff_ticket","value":"Ottofest (personale)","id":32,"price":75},
              {"key":"staff_ticket","value":"Ekstra","id":33,"price":50},
              {"key":"sub_total","value":245}
            ]
            """,
            outcome.Categories["entry"]
        );
        AssertJson(
            """[{"key":"staff_ticket","value":"Junior (personale)","id":34,"price":30},{"key":"sub_total","value":30}]""",
            outcome.Categories["junior"]
        );
        Assert.Equal(120 + 75 + 50 + 30, outcome.Total);
        Assert.Equal(outcome.Total, outcome.Plan.OriginalPrice);
    }

    // Freeloader: a category staff give, which the signup doesn't offer
    private const int Freeloader = 5;

    private static (Outcome Outcome, Participant Participant) EditByFreeloader(JsonObject signup, Context context)
    {
        var participant = new Participant { Id = 7, CategoryId = Freeloader };
        var edit = context with { PreviousValues = new Dictionary<string, string> { ["participant"] = "Freeloader" } };
        return (SignupEngine.Apply(signup, edit, participant), participant);
    }

    [Fact]
    public void AnEdit_KeepsACategoryStaffGave()
    {
        // The user, 2026-12-07. The load sends the category's name, which the form sends back; the previous system set the category
        // the form sent, so a Freeloader who edited became a Deltager.
        var (outcome, participant) = EditByFreeloader(Valid("Freeloader"), BaseContext);

        Assert.False(outcome.HasErrors, outcome.Errors.ToJsonString());
        Assert.Equal(Freeloader, participant.CategoryId);
        Assert.Equal("Freeloader", (string?)Line(outcome, "practical", "participant")["value"]);
    }

    [Theory]
    [InlineData("Deltager")]
    [InlineData("Arrangør")]
    public void AnEdit_CantChangeACategoryStaffGave(string category)
    {
        var (outcome, participant) = EditByFreeloader(Valid(category), BaseContext);

        AssertJson(
            $$"""{"type":"option_disabled","id":"participant","value":"{{category}}"}""",
            Error(outcome, "practical", "option_disabled")
        );
        Assert.Equal(Freeloader, participant.CategoryId);
    }

    [Fact]
    public void AnEdit_KeepsACategoryStaffGave_ThoughTheFormsRadioDoesntHaveIt()
    {
        var signup = SeededSignup();
        signup["practical"]!["participant"] = "Freeloader";

        var (outcome, participant) = EditByFreeloader(signup, SeededContext());

        Assert.False(outcome.HasErrors, outcome.Errors.ToJsonString());
        Assert.Equal(Freeloader, participant.CategoryId);
    }

    [Fact]
    public void ANewParticipant_CantPickACategoryStaffGive()
    {
        var (outcome, _) = Apply(Valid("Freeloader"));

        Assert.Contains("wrong_enum", ErrorTypes(outcome, "practical"));
    }

    [Theory]
    [InlineData(true, new[] { 13, 16, 24 })]
    [InlineData(false, new[] { 24 })]
    public void AnEdit_KeepsTheTicketsWhoseTickCantBeSent(bool late, int[] kept)
    {
        // B4: in the late signup the junior page is closed, so the previous system dropped a junior's junior ticket; the sparkling
        // wine's item is closed too (the previous system kept its id 81). A type no tick buys (Other) can't be sent either. The
        // mattress's tick can be sent, so it goes when it isn't ticked.
        var context = BaseContext with
        {
            IsLate = late,
            MainConfig = SignupFormJson.ParseConfig(
                """
                {
                  "age_kid": 15, "age_young": 21, "max_junior_tickets": 2, "max_junior_reserve": 10,
                  "main_signup_only": { "pages": ["activity", "junior"], "items": { "entry": ["misc:party1"] } }
                }
                """
            ),
            OwnTickets =
            [
                TicketType(13),
                TicketType(16),
                TicketType(15),
                Ticket(24, 10, TicketKind.Other),
                TicketType(1),
            ],
        };
        var signup = Valid("entry", new JsonObject { ["entry:partout"] = "on" });

        var (outcome, _) = Apply(signup, context);

        Assert.Equal([1], outcome.Plan.TicketTypeIds);
        Assert.Equal(kept, outcome.Plan.KeptTicketTypeIds);
        Assert.Equal(400, outcome.Total);
    }

    [Theory]
    [InlineData(false, 14)]
    [InlineData(true, 13)]
    public void AJuniorWithAJuniorTicket_KeepsIt_WhenTheJuniorTicketsAreGone(bool hasJuniorTicket, int ticket)
    {
        // The previous system: the reserve ticket once the junior tickets are gone, unless the participant has a junior ticket
        var signup = Valid("junior", new JsonObject { ["junior:entrance"] = "on" }, "Juniordeltager", Child);
        var context = BaseContext with
        {
            JuniorParticipantCount = 2,
            OwnTickets = hasJuniorTicket ? [TicketType(13)] : [],
        };

        var (outcome, _) = Apply(signup, context);

        Assert.Equal([ticket], outcome.Plan.TicketTypeIds);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void AReserveEdit_KeepsTheReserveTicket_EvenWhenCapacityFreesUp(int juniors)
    {
        var signup = Valid("junior", new JsonObject { ["junior:entrance"] = "on" }, "Juniordeltager", Child);
        var context = BaseContext with
        {
            JuniorParticipantCount = juniors,
            OwnTickets = [TicketType(14)],
        };

        var (outcome, _) = Apply(signup, context);

        Assert.False(outcome.HasErrors, outcome.Errors.ToJsonString());
        Assert.Equal([14], outcome.Plan.TicketTypeIds);
        Assert.Equal(110, outcome.Total);
    }

    [Theory]
    [InlineData(70, false)]
    [InlineData(0, true)]
    public void AnEdit_MayKeepAChoiceTheRulesClose(int juniors, bool late)
    {
        // Juniordeltager is closed once the junior tickets are gone and in the late signup; a junior keeps it (the plugin
        // silently made them Deltager). Another participant still can't pick it.
        var signup = SeededSignup();
        signup["practical"]!["participant"] = "Juniordeltager";
        signup["practical"]!["birthdate"] = Child;
        var context = SeededContext(SeededValues(juniors: juniors)) with
        {
            IsLate = late,
            JuniorParticipantCount = juniors,
        };
        var junior = context with
        {
            PreviousValues = new Dictionary<string, string> { ["participant"] = "Juniordeltager" },
        };
        var other = context with { PreviousValues = new Dictionary<string, string> { ["participant"] = "Deltager" } };

        var (kept, participant) = Apply(signup, junior);
        var (refused, _) = Apply(signup.DeepClone().AsObject(), other);

        Assert.DoesNotContain("option_disabled", ErrorTypes(kept, "practical"));
        Assert.Equal(ParticipantCategory.JuniorId, participant.CategoryId);
        Assert.Contains(late ? "late_selection_closed" : "option_disabled", ErrorTypes(refused, "practical"));
    }

    [Theory]
    [InlineData(true, new[] { ParticipantLanguage.English })]
    [InlineData(false, new ParticipantLanguage[0])]
    public void AnEdit_KeepsTheActivityLanguages_WhileTheActivityPageIsClosed(
        bool late,
        ParticipantLanguage[] languages
    )
    {
        // The activity page is closed in the late signup; the previous system emptied the languages. On time, an open page that
        // isn't sent has none ticked, as in the previous system.
        var context = BaseContext with
        {
            IsLate = late,
            PreviouslyTicked = new HashSet<string> { "activity_language:engelsk" },
        };

        var (_, participant) = Apply(Valid(), context);

        Assert.Equal(languages, participant.ActivityLanguages);
    }

    [Fact]
    public void AnEdit_KeepsASleepingAreaWhoseCheckboxIsDisabled()
    {
        var context = WithItems("entry", Item("sleeping_area:family", disabled: true)) with
        {
            PreviouslyTicked = new HashSet<string> { "sleeping_area:family", "sleeping_area:regular" },
        };
        var signup = Valid("entry", new JsonObject { ["sleeping:partout"] = "on" });

        var (_, participant) = Apply(signup, context);

        Assert.Equal([SleepingArea.Family], participant.SleepingAreas);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void HeroAvailability_IsReplaced_UnlessNoOpenPageHasTheGrid(bool late, bool replaces)
    {
        var context = BaseContext with
        {
            IsLate = late,
            MainConfig = SignupFormJson.ParseConfig("""{"age_kid": 15, "main_signup_only": {"pages": ["hero"]}}"""),
        };

        var (outcome, _) = Apply(Valid(), context);

        Assert.Equal(replaces, outcome.Plan.ReplacesHeroAvailability);
    }

    [Fact]
    public void ANewSignup_KeepsNothing()
    {
        var (outcome, participant) = Apply(Valid("entry", new JsonObject { ["entry:partout"] = "on" }));

        Assert.Equal([1], outcome.Plan.TicketTypeIds);
        Assert.Empty(outcome.Plan.KeptTicketTypeIds);
        Assert.Empty(participant.ActivityLanguages);
    }

    [Theory]
    [InlineData(TicketKind.Entrance, true, 1, "entry:partout", "on")]
    [InlineData(TicketKind.Entrance, false, 3, "entry:3", "on")]
    [InlineData(TicketKind.Sleeping, true, 1, "sleeping:partout", "on")]
    [InlineData(TicketKind.Sleeping, false, 1, "sleeping:1", "on")]
    [InlineData(TicketKind.Junior, true, 1, "junior:entrance", "on")]
    [InlineData(TicketKind.JuniorReserve, true, 1, "junior:entrance", "on")]
    [InlineData(TicketKind.AleaMembership, true, 1, "misc:alea", "on")]
    [InlineData(TicketKind.TicketFee, true, 1, "misc:ticket_fee", "on")]
    [InlineData(TicketKind.Mattress, true, 1, "misc:mattres", "on")]
    [InlineData(TicketKind.Bus, true, 1, "misc:fastaval_bus", "on")]
    [InlineData(TicketKind.Party, true, 1, "misc:party1", "on")]
    [InlineData(TicketKind.RichUncle, true, 1, "misc:extra_support", "300")]
    [InlineData(TicketKind.SecretUncle, true, 1, "misc:secret_support", "300")]
    [InlineData(TicketKind.Parent, true, 1, null, null)]
    [InlineData(TicketKind.BankFee, true, 1, null, null)]
    [InlineData(TicketKind.Other, true, 1, null, null)]
    [InlineData(TicketKind.Entrance, false, 0, null, null)]
    public void TickOf_IsTheSignupsTickForATicketType(
        TicketKind kind,
        bool partout,
        int day,
        string? key,
        string? value
    )
    {
        // The previous system loadSignup; day 0 is the day before the convention
        var tick = TickOf(Ticket(1, 300, kind, partout, day), Start);

        Assert.Equal(key, tick?.Key);
        Assert.Equal(value, tick?.Value);
    }

    [Fact]
    public void ADayTicket_HasNoTick_WithoutTheConventionsStart()
    {
        Assert.Null(TickOf(Ticket(6, 120, TicketKind.Entrance, partout: false), null));
        Assert.Equal("participant", BuyingKey(TicketType(12), Start));
    }

    private static TicketOption TicketType(int id) => Tickets.Single(ticket => ticket.Id == id);
}
