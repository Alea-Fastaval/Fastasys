using Fastasys.ApiService.ReadProjections.Signup;
using Fastasys.ApiService.Modules.Signup.Evaluation;
using Fastasys.ApiService.Modules.Signup.Forms;
using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Wear.Contracts;
using System.Text.Json.Nodes;
using System.Text.Json;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Services;

namespace Fastasys.Tests;

// Pins the signup's load (the previous system SignupApiModel::loadSignup), ported on 2026-12-07 as part of step 9d, with B13 (what
// can't be loaded is a warning) and B19 (values stay text).
public class SignupPrefillTests
{
    private static readonly DateOnly Start = new(2027, 3, 24);

    private static SignupItemDefinition Item(string id, string? advanced = null) =>
        new()
        {
            FieldKey = id,
            Advanced = advanced == null ? null : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(advanced),
        };

    private static SignupPageDefinition Page(int order, params SignupItemDefinition[] items) =>
        new() { Order = order, Sections = [new SignupSectionDefinition { Items = items }] };

    private static readonly SignupEngine.Context Context = new()
    {
        Pages = new Dictionary<string, SignupPageDefinition>
        {
            ["practical"] = Page(
                1,
                Item("participant"),
                Item("fornavn"),
                Item("postnummer"),
                Item("mobiltlf"),
                Item("email"),
                Item("email-confirm", """{"equals": "email", "no_submit": "true"}"""),
                Item("use_nickname", """{"no_submit": true}"""),
                Item("nickname"),
                Item("birthdate"),
                Item("main_lang"),
                Item("medbringer_mobil"),
                Item("gdpr_accept"),
                Item("knows_fastaval_from"),
                Item("gm_max"),
                Item("favourite_colour"),
                Item("misc:alea")
            ),
            ["entry"] = Page(
                2,
                Item("entry:partout"),
                Item("entry:1"),
                Item("sleeping:partout"),
                Item("note:sleeping")
            ),
            ["together"] = Page(
                3,
                Item("together:hero", """{"no_submit": true}"""),
                Item("together:gm", """{"no_submit": true}"""),
                Item("together:rules", """{"no_submit": true}"""),
                Item("together:prepare", """{"no_submit": true}"""),
                Item("ready_mandag")
            ),
            ["junior"] = Page(4, Item("junior:contact_name"), Item("junior:plus")),
        },
        MainConfig = [],
        ChoiceCount = 4,
        ConventionStart = Start,
        Servings = new Dictionary<int, ServingOption>
        {
            [5] = new(
                5,
                Start,
                new Dictionary<int, FoodOption> { [101] = new(101, 40m, MealPeriod.Breakfast) }
            ),
        },
        Runs = new Dictionary<int, SignupEngine.RunOption>
        {
            [1] = Run(1, ActivityType.Scenario),
            [2] = Run(2, ActivityType.BoardGame),
            [3] = Run(3, ActivityType.Scenario, canSignUp: false),
        },
    };

    private static SignupEngine.RunOption Run(int id, ActivityType type, bool canSignUp = true) =>
        new(
            id,
            id * 10,
            null,
            1,
            30,
            false,
            type,
            canSignUp,
            false,
            ActivityLanguage.DanishAndEnglish,
            0,
            5,
            Start,
            Start.ToDateTime(new TimeOnly(10, 0), DateTimeKind.Utc),
            Start.ToDateTime(new TimeOnly(14, 0), DateTimeKind.Utc)
        );

    private static TicketType TicketType(
        int id,
        TicketKind kind,
        bool partout = true,
        int day = 1,
        int price = 0,
        bool offered = true
    ) =>
        new()
        {
            Id = id,
            Name = $"Type {id}",
            Price = price,
            Day = Start.AddDays(day - 1),
            Kind = kind,
            IsAllConvention = partout,
            IsOfferedInSignup = offered,
        };

    private static Participant Junior() =>
        new()
        {
            Id = 42,
            CategoryId = ParticipantCategory.JuniorId,
            Category = new ParticipantCategory { Id = ParticipantCategory.JuniorId, Name = "Junior" },
            FirstName = "Test",
            ZipCode = "0800",
            PhoneNumber = "+4612345678",
            Email = "test@example.invalid",
            BirthDate = new DateOnly(2014, 1, 2),
            PreferredLanguage = PreferredLanguage.English,
            SmsSignup = false,
            GdprAcceptedAt = new DateTime(2027, 2, 2, 0, 0, 0, DateTimeKind.Utc),
            KnowsFastavalFrom = 7,
            Pronouns = "fs",
        };

    private static JsonObject Build(Participant participant) => SignupPrefill.Build(participant, Context).Signup;

    [Fact]
    public void TheFields_AreTheFormsValues_AsText()
    {
        // B19: the previous system's JSON_NUMERIC_CHECK made "0800" the number 800 and dropped the phone number's "+". A ticked
        // checkbox is "on", an unticked one "" (the previous system: ja/nej). Every item with a colon is "" until filled.
        var signup = Build(Junior());

        Assert.Equal("Juniordeltager", (string?)signup["participant"]);
        Assert.Equal("0800", (string?)signup["postnummer"]);
        Assert.Equal("+4612345678", (string?)signup["mobiltlf"]);
        Assert.Equal("2014-01-02", (string?)signup["birthdate"]);
        Assert.Equal("en", (string?)signup["main_lang"]);
        Assert.Equal("", (string?)signup["medbringer_mobil"]);
        Assert.Equal("on", (string?)signup["gdpr_accept"]);
        Assert.Equal("7", (string?)signup["knows_fastaval_from"]);
        Assert.Equal("", (string?)signup["gm_max"]);
        Assert.Equal("", (string?)signup["entry:partout"]);
        Assert.Equal("", (string?)signup["misc:alea"]);
        Assert.Equal("fs", (string?)signup["pronouns"]);
        Assert.Equal("0", (string?)signup["misc:extra_support"]);
    }

    [Fact]
    public void AConfirmation_GetsTheValueItEquals_AndOtherItemsThatArentSent_AreLeftOut()
    {
        var result = SignupPrefill.Build(Junior(), Context);

        Assert.Equal("test@example.invalid", (string?)result.Signup["email-confirm"]);
        Assert.False(result.Signup.ContainsKey("use_nickname"));
        Assert.Equal("""[{"type":"no_field","info":"participant favourite_colour"}]""", result.Warnings.ToJsonString());
    }

    [Theory]
    [InlineData(ParticipantCategory.ParticipantId, false, "Deltager")]
    [InlineData(ParticipantCategory.ParentId, false, "Forælder")]
    [InlineData(ParticipantCategory.OrganizerId, true, "Arrangør")]
    [InlineData(9, true, "Arrangør")]
    [InlineData(5, false, "Freeloader")]
    public void TheCategory_IsTheSignupsValue(int categoryId, bool isOrganizer, string value)
    {
        // The previous system: Arrangør for every organizer category, else the category's name
        var participant = Junior();
        participant.CategoryId = categoryId;
        participant.Category = new ParticipantCategory
        {
            Id = categoryId,
            Name = "Freeloader",
            IsOrganizer = isOrganizer,
        };

        Assert.Equal(value, (string?)Build(participant)["participant"]);
    }

    [Fact]
    public void ANickname_TicksTheCheckboxThatShowsIt()
    {
        var participant = Junior();
        participant.Nickname = "Testy";

        Assert.Equal("on", (string?)Build(participant)["use_nickname"]);
    }

    [Fact]
    public void TheTickets_AreTheirTicks_StaffGivenOnesToo()
    {
        // Agreed 2026-12-07: GRATIST Partout shows as entry:partout. The parent's ticket and the bank fee have no tick;
        // a type no tick shows is a warning (the previous system: unknown_entry, which failed the whole load, B13).
        var participant = Junior();
        participant.Tickets =
        [
            Own(TicketType(1, TicketKind.Entrance, offered: false)),
            Own(TicketType(2, TicketKind.Sleeping, partout: false, day: 2)),
            Own(TicketType(3, TicketKind.RichUncle, price: 300)),
            Own(TicketType(4, TicketKind.BankFee)),
            Own(TicketType(5, TicketKind.Parent)),
            Own(TicketType(6, TicketKind.Other)),
        ];

        var result = SignupPrefill.Build(participant, Context);

        Assert.Equal("on", (string?)result.Signup["entry:partout"]);
        Assert.Equal("on", (string?)result.Signup["sleeping:2"]);
        Assert.Equal("300", (string?)result.Signup["misc:extra_support"]);
        Assert.Equal("0", (string?)result.Signup["misc:secret_support"]);
        Assert.Contains(
            """{"type":"unknown_entry","info":"Type 6"}""",
            result.Warnings.Select(warning => warning!.ToJsonString())
        );
    }

    [Fact]
    public void AJuniorWithAnEntrance_HasJuniorPlus()
    {
        // The previous system: a Juniordeltager with an entrance ticket
        var participant = Junior();
        var without = Build(participant);
        participant.Tickets = [Own(TicketType(1, TicketKind.Entrance))];

        Assert.Equal("", (string?)without["junior:plus"]);
        Assert.Equal("on", (string?)Build(participant)["junior:plus"]);
    }

    [Fact]
    public void Food_IsTheServingOfItsDay()
    {
        // An inactive food type isn't in the signup and its orders stay on an edit, so it isn't shown
        var participant = Junior();
        participant.Foods =
        [
            Food(101, Start, active: true),
            Food(102, Start, active: false),
            Food(101, Start.AddDays(3), active: true),
        ];

        var result = SignupPrefill.Build(participant, Context);

        Assert.Equal("101", (string?)result.Signup["food:5"]);
        Assert.Single(result.Signup, entry => entry.Key.StartsWith("food:", StringComparison.Ordinal));
        Assert.Equal(
            """[{"type":"no_field","info":"participant favourite_colour"},{"type":"unknown_food","food_type_id":101,"date":"2027-03-27"}]""",
            result.Warnings.ToJsonString()
        );
    }

    [Fact]
    public void HeroAvailability_ForAnyCategory_IsTheGrid()
    {
        // Availability for a category was added by staff and stays on an edit
        var participant = Junior();
        participant.HeroAvailability =
        [
            new ParticipantHeroAvailability { Date = Start.AddDays(1), Period = HeroPeriod.Evening },
            new ParticipantHeroAvailability
            {
                Date = Start.AddDays(2),
                Period = HeroPeriod.Morning,
                CategoryId = 3,
            },
        ];

        var signup = Build(participant);

        Assert.Equal("on", (string?)signup["hero:2027-03-25-evening"]);
        Assert.False(signup.ContainsKey("hero:2027-03-26-morning"));
        Assert.Equal("on", (string?)signup["together:hero"]);
    }

    [Fact]
    public void Wishes_AreTheirChoices_AndGameMasterWishesTickTheirDuty()
    {
        // N = 4 priorities: N + 1 to be game master, N + 2 to be game master and play. The previous system added the two numbers, so
        // a game master wish with a 2nd priority wish to play became 7; it is 6, the form's choice. A wish on a run
        // without signup isn't in the form and stays on an edit.
        var participant = Junior();
        participant.Signups =
        [
            Wish(1, RunSeatRole.GameMaster, 0),
            Wish(1, RunSeatRole.Player, 2),
            Wish(2, RunSeatRole.GameMaster, 0),
            Wish(3, RunSeatRole.Player, 1),
            Wish(99, RunSeatRole.Player, 3),
        ];

        var signup = Build(participant);

        Assert.Equal("6", (string?)signup["activity:1"]);
        Assert.Equal("5", (string?)signup["activity:2"]);
        Assert.False(signup.ContainsKey("activity:3"));
        Assert.False(signup.ContainsKey("activity:99"));
        Assert.Equal("on", (string?)signup["together:gm"]);
        Assert.Equal("on", (string?)signup["together:rules"]);
    }

    [Fact]
    public void LanguagesSleepingAreasAndSetupHelp_AreTicked()
    {
        var participant = Junior();
        participant.ActivityLanguages = [ParticipantLanguage.English, ParticipantLanguage.Scandinavian];
        participant.SleepingAreas = [SleepingArea.Sober];
        participant.SetupHelpMonday = true;

        var signup = Build(participant);

        Assert.Equal("on", (string?)signup["activity_language:engelsk"]);
        Assert.Equal("on", (string?)signup["activity_language:skandinavisk"]);
        Assert.False(signup.ContainsKey("activity_language:dansk"));
        Assert.Equal("on", (string?)signup["sleeping_area:sober"]);
        Assert.Equal("on", (string?)signup["ready_mandag"]);
        Assert.Equal("on", (string?)signup["together:prepare"]);
    }

    [Fact]
    public void WearOrders_AreInTheShapeSubmitTakes()
    {
        var participant = Junior();
        var order = new ParticipantWearOrder
        {
            Id = 7,
            Amount = 2,
            WearPrice = new WearPrice
            {
                WearTypeId = 3,
                Price = 150,
                ParticipantCategoryId = 1,
            },
        };
        order.Attributes =
        [
            new ParticipantWearOrderAttribute
            {
                AttributeId = 202,
                Attribute = new WearAttribute { Id = 202, Kind = WearAttributeKind.Size },
            },
            new ParticipantWearOrderAttribute
            {
                AttributeId = 203,
                Attribute = new WearAttribute { Id = 203, Kind = WearAttributeKind.Color },
            },
        ];
        participant.WearOrders = [order];

        Assert.Equal(
            """[{"id":7,"wear_id":3,"amount":2,"price":150,"price_category":1,"attributes":{"color":203,"size":202}}]""",
            Build(participant)["wear_orders"]!.ToJsonString()
        );
    }

    [Fact]
    public void TheNotesAndJuniorContact_AreTheirFields()
    {
        // The previous system's explode(":") cut values with a colon and made a "junior:" key of the last, empty line
        var participant = Junior();
        participant.SleepingNote = "Snorker";
        participant.JuniorContact = "Navn: Kontakt Person\nTelefon: 12345678\nEmail: kontakt@example.invalid\n";
        participant.JuniorComment = "Klokken 10:30";

        var signup = Build(participant);

        Assert.Equal("Snorker", (string?)signup["note:sleeping"]);
        Assert.Equal("Kontakt Person", (string?)signup["junior:contact_name"]);
        Assert.Equal("12345678", (string?)signup["junior:contact_number"]);
        Assert.Equal("kontakt@example.invalid", (string?)signup["junior:contact_mail"]);
        Assert.Equal("Klokken 10:30", (string?)signup["note:junior_comment"]);
        Assert.False(signup.ContainsKey("junior:"));
    }

    [Fact]
    public void AnEditsContext_HasThePreviousValuesTicksAndTickets()
    {
        var participant = Junior();
        participant.Tickets = [Own(TicketType(1, TicketKind.Entrance, offered: false))];

        var context = SignupPrefill.ForEdit(Context, participant);

        Assert.Equal("Juniordeltager", context.PreviousValues["participant"]);
        Assert.Contains("entry:partout", context.PreviouslyTicked);
        Assert.Contains("gdpr_accept", context.PreviouslyTicked);
        Assert.DoesNotContain("medbringer_mobil", context.PreviouslyTicked);
        Assert.False(context.PreviousValues.ContainsKey("wear_orders"));
        Assert.False(Assert.Single(context.OwnTickets).IsOfferedInSignup);
    }

    private static ParticipantTicket Own(TicketType type) => new() { TicketTypeId = type.Id, TicketType = type };

    private static ParticipantFood Food(int typeId, DateOnly date, bool active) =>
        new()
        {
            FoodTypeId = typeId,
            FoodType = new FoodType { Id = typeId, IsActive = active },
            Date = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
        };

    private static ScheduleSignup Wish(int scheduleId, RunSeatRole role, int priority) =>
        new()
        {
            ScheduleId = scheduleId,
            Role = role,
            Priority = priority,
        };
}
