using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
using Fastasys.ApiService.Modules.Signup.Public;
using Fastasys.ApiService.Modules.Signup.Forms;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Wear.Contracts;
using System.Net;
using System.Text.Json.Nodes;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Fastasys.Tests;

// Pins the previous system's public signup API (SignupApiController / SignupApiModel: pagelist, page, configlist, config, food,
// activities, wear), ported on 2026-12-06 as step 9a, with main's food model and typed lists for the new client.
public class SignupPublicTests(TestWebApplicationFactory factory) : IClassFixture<TestWebApplicationFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    // Fastaval 2027; the signup ends 28 February, Junior opens 10 February at 19:00 Danish time
    private static readonly ConventionOptions Convention = new()
    {
        Start = new DateOnly(2027, 3, 24),
        End = new DateOnly(2027, 3, 29),
        SignupStart = new DateOnly(2027, 2, 1),
        SignupEnd = new DateOnly(2027, 2, 28),
        JuniorSignupStart = new DateTime(2027, 2, 10, 19, 0, 0),
        PayByDay = new DateOnly(2027, 3, 30),
    };

    private static readonly DateTimeOffset BeforeJunior = new(2027, 2, 5, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset OnTime = new(2027, 2, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Late = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);

    private const string MainConfig = """
        {
          "age_young": 21,
          "max_junior_tickets": 60,
          "max_junior_reserve": 10,
          "main_signup_only": {
            "pages": ["activity", "food"],
            "items": { "extra": ["misc:party1"], "welcome": null },
            "options": { "practical": { "participant": ["Juniordeltager"] } }
          },
          "dkk": { "en": "DKK", "da": "kr." }
        }
        """;

    private static FastasysDbContext CreateDbContext()
    {
        var context = new FastasysDbContext(
            new DbContextOptionsBuilder<FastasysDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options
        );
        context.Database.EnsureCreated();
        return context;
    }

    private static SignupController Signup(
        FastasysDbContext db,
        DateTimeOffset now,
        ConventionOptions? convention = null
    ) =>
        SignupModuleTestServices.Create(db, Options.Create(convention ?? Convention), new TestClock(now),
            new SignupPasswordGuard(Options.Create(new SignupClientOptions())));

    private static T Value<T>(ActionResult<T> result) =>
        Assert.IsAssignableFrom<T>(Assert.IsAssignableFrom<ObjectResult>(result.Result).Value);

    private static string Page(int order, string slug) =>
        $$"""{"slug":{"en":"{{slug}}","da":"{{slug}}-da"},"title":{"en":"T","da":"T"},"order":{{order}},"sections":[]}""";

    // The signup switched on, the main config and pages in a shuffled order
    private static async Task<FastasysDbContext> FormAsync()
    {
        var db = CreateDbContext();
        // The row is seeded closed
        (await db.SignupSettings.SingleAsync(Ct)).IsOpen = true;
        db.SignupConfigModules.AddRange(
            new SignupConfigModule { Key = "main", Definition = MainConfig },
            new SignupConfigModule
            {
                Key = "food",
                Definition = """{"breakfast":{"en":"Breakfast","da":"Morgenmad"}}""",
            },
            new SignupConfigModule { Key = "activities", Definition = """{"day_cutoff":4}""" }
        );
        db.SignupFormPages.AddRange(
            new SignupFormPage { Key = "junior", Definition = Page(9, "junior") },
            new SignupFormPage { Key = "activity", Definition = Page(5, "activities") },
            new SignupFormPage { Key = "welcome", Definition = Page(1, "welcome") },
            new SignupFormPage { Key = "extra", Definition = Page(6, "extra") },
            new SignupFormPage { Key = "food", Definition = Page(5, "food") }
        );
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        return db;
    }

    // --- The pages (getAllPages, getPage) ---

    [Fact]
    public async Task ThePublicForm_DropsTheRetiredOwnGameFieldFromStoredDefinitions()
    {
        using var db = await FormAsync();
        const string definition = """
            {"order":3,"sections":[{"items":[
                {"type":"text_input","infosys_id":"work_area"},
                {"type":"text_input","infosys_id":"game_id","required":true}
            ]}]}
            """;
        db.SignupFormPages.Add(new SignupFormPage { Key = "organizer", Definition = definition });
        await db.SaveChangesAsync(Ct);

        var page = Value(await Signup(db, OnTime).GetPage("organizer", Ct));
        var section = Assert.IsType<JsonObject>(Assert.Single(page["sections"]!.AsArray()));
        var item = Assert.IsType<JsonObject>(Assert.Single(section["items"]!.AsArray()));
        Assert.Equal("work_area", (string?)item["infosys_id"]);
        Assert.Equal(definition, await db.SignupFormPages.Where(p => p.Key == "organizer")
            .Select(p => p.Definition).SingleAsync(Ct));
    }

    [Fact]
    public async Task ThePageList_IsInOrder_WithoutJuniorBeforeItOpens()
    {
        // The previous system skipped 'junior' before con.juniorsignup; the list gives the slug and order of the rest
        using var db = await FormAsync();

        var pages = Value(await Signup(db, BeforeJunior).GetPages(Ct));

        Assert.Equal(["welcome", "activity", "food", "extra"], pages.Select(page => page.Key));
        Assert.Equal([1, 5, 5, 6], pages.Select(page => page.Order));
        Assert.Equal("activities-da", pages[1].Slug!.Danish);
    }

    [Fact]
    public async Task ThePageList_HasJuniorOnceItOpens()
    {
        using var db = await FormAsync();

        var pages = Value(await Signup(db, OnTime).GetPages(Ct));

        Assert.Equal(["welcome", "activity", "food", "extra", "junior"], pages.Select(page => page.Key));
    }

    [Fact]
    public async Task ThePageList_LeavesOutTheMainSignupOnlyPages_WhenLate()
    {
        // The previous system: after con.signupend the pages in main_signup_only.pages aren't in the list
        using var db = await FormAsync();

        var pages = Value(await Signup(db, Late).GetPages(Ct));

        Assert.Equal(["welcome", "extra"], pages.Select(page => page.Key));
    }

    [Fact]
    public async Task ThePageList_HasNoJunior_WhileTheSignupIsSwitchedOff()
    {
        // Fastasys's junior signup needs the signup to be open (step 2)
        using var db = await FormAsync();
        (await db.SignupSettings.SingleAsync(Ct)).IsOpen = false;
        await db.SaveChangesAsync(Ct);

        var pages = Value(await Signup(db, OnTime).GetPages(Ct));

        Assert.DoesNotContain("junior", pages.Select(page => page.Key));
    }

    [Fact]
    public async Task APage_GetsItsDisabledItemsAndOptions_WhenLate()
    {
        // The previous system getPage: late, main_signup_only.items / .options for the page are added
        using var db = await FormAsync();

        var onTime = Value(await Signup(db, OnTime).GetPage("extra", Ct));
        var extra = Value(await Signup(db, Late).GetPage("extra", Ct));
        var practical = SignupPublicContent.PageForSignup(
            "practical",
            Page(2, "p"),
            JsonNode.Parse(MainConfig)!.AsObject(),
            true
        );

        Assert.Null(onTime["disabled_items"]);
        Assert.Equal("""["misc:party1"]""", extra["disabled_items"]!.ToJsonString());
        Assert.Null(extra["disabled_options"]);
        Assert.Equal("""{"participant":["Juniordeltager"]}""", practical["disabled_options"]!.ToJsonString());
        Assert.Null(practical["disabled_items"]);
        // Added after the page's own keys, like PHP
        Assert.Equal(["slug", "title", "order", "sections", "disabled_items"], extra.Select(entry => entry.Key));
    }

    [Fact]
    public void LatePracticalPageHidesMisleadingJuniorOpeningAndCapacityMessages()
    {
        const string definition = """
            {"order":1,"sections":[{"items":[
              {"type":"paragraph","text_id":"practical-junior-reserve-text"},
              {"type":"paragraph","text_id":"practical-junior-closed-text"},
              {"type":"radio","infosys_id":"participant","options":[{"value":"Deltager"},{"value":"Juniordeltager"},{"value":""}]}
            ]}]}
            """;
        var ordinary = SignupPublicContent.PageForSignup("practical", definition, null, false);
        var late = SignupPublicContent.PageForSignup("practical", definition, null, true);
        Assert.Equal(3, ordinary["sections"]![0]!["items"]!.AsArray().Count);
        var participant = Assert.Single(late["sections"]![0]!["items"]!.AsArray());
        Assert.Equal(["Deltager", "Juniordeltager"], participant!["options"]!.AsArray().Select(option => (string?)option!["value"]));
        Assert.Equal("Juniordeltager", (string?)late["disabled_options"]!["participant"]![0]);
    }

    [Fact]
    public async Task APage_CanBeRead_EvenWhenTheListLeavesItOut()
    {
        // The previous system's getPage didn't skip pages; a null entry in main_signup_only (PHP isset) adds nothing
        using var db = await FormAsync();

        var activity = Value(await Signup(db, Late).GetPage("activity", Ct));
        var welcome = Value(await Signup(db, Late).GetPage("welcome", Ct));
        var missing = await Signup(db, Late).GetPage("nope", Ct);

        Assert.Equal(5, (int)activity["order"]!);
        Assert.Null(welcome["disabled_items"]);
        Assert.IsType<NotFoundObjectResult>(missing.Result);
    }

    [Fact]
    public void HiddenPages_PinsTheRules()
    {
        var main = JsonNode.Parse(MainConfig)!.AsObject();

        Assert.Empty(SignupPublicContent.HiddenPages(main, isLate: false, isJuniorOpen: true));
        Assert.Equal(["junior"], SignupPublicContent.HiddenPages(main, isLate: false, isJuniorOpen: false));
        Assert.Equal(
            ["activity", "food", "junior", "wear"],
            SignupPublicContent.HiddenPages(main, isLate: true, isJuniorOpen: true).Order()
        );
        // Even missing or modified designer configuration cannot reopen planned orders.
        Assert.Equal(["activity", "food", "junior", "wear"], SignupPublicContent.HiddenPages(null, isLate: true, isJuniorOpen: false).Order());
        var movedModule = new SignupPageDefinition { Sections = [new SignupSectionDefinition { Module = "wear" }] };
        Assert.Contains("custom-page", SignupPublicContent.HiddenPages(null, true, true,
            new Dictionary<string, SignupPageDefinition> { ["custom-page"] = movedModule }));
    }

    // --- The config (getConfigList, getConfig) ---

    [Fact]
    public async Task TheConfigList_HasTheModulesKeys()
    {
        using var db = await FormAsync();

        Assert.Equal(["activities", "food", "main"], Value(await Signup(db, OnTime).GetConfigList(Ct)));
    }

    [Fact]
    public async Task AConfigModule_IsAsStored_ExceptMain()
    {
        using var db = await FormAsync();

        var food = Value(await Signup(db, OnTime).GetConfig("food", Ct));
        var missing = await Signup(db, OnTime).GetConfig("nope", Ct);

        Assert.Equal("""{"breakfast":{"en":"Breakfast","da":"Morgenmad"}}""", food.ToJsonString());
        Assert.IsType<NotFoundObjectResult>(missing.Result);
    }

    [Fact]
    public async Task Main_GetsTheComputedValues_AfterItsOwnKeys()
    {
        // The previous system getConfig('main'): the dates, junior_signup_open, text_replacement, autocomplete and the counts,
        // appended in this order. The previous system's no_edit (for its own config editor) isn't sent.
        using var db = await FormAsync();

        var main = Value(await Signup(db, OnTime).GetConfig("main", Ct));

        Assert.Equal(
            [
                "age_young",
                "max_junior_tickets",
                "max_junior_reserve",
                "main_signup_only",
                "dkk",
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
            ],
            main.Select(entry => entry.Key)
        );
        Assert.Equal("2027-02-28", (string)main["signup_end"]!);
        Assert.Equal("2027-03-30", (string)main["paybyday"]!);
        Assert.Equal("2027-03-24", (string)main["con_start"]!);
        Assert.True((bool)main["junior_signup_open"]!);
        Assert.Equal(
            """{"junior_signup_time":{"en":"Feb 10th at 7:00 pm","da":"10/2 kl. 19:00"}}""",
            main["text_replacement"]!.ToJsonString()
        );
        // No bank fee type: the previous system left the key out
        Assert.Null(main["bank_fee"]);
    }

    [Fact]
    public async Task Main_ExcludesAnnulledParticipantsAndResolvesRegistration()
    {
        using var db = await FormAsync();
        db.Participants.AddRange(
            Participant(1, p => p.FinancialSupport = true),
            // The previous system's counts included annulled participants; Fastasys leaves them out (agreed deviation)
            Participant(2, p =>
            {
                p.FinancialSupport = true;
                p.IsAnnulled = true;
                p.CategoryId = ParticipantCategory.JuniorId;
            }),
            Participant(3, p => p.CategoryId = ParticipantCategory.JuniorId),
            Participant(4)
        );
        db.TicketTypes.AddRange(
            new TicketType
            {
                Id = 1,
                Name = "Fastavalbussen",
                Kind = TicketKind.Bus,
                Price = 100,
            },
            new TicketType
            {
                Id = 2,
                Name = "Bankoverførselsgebyr",
                Kind = TicketKind.BankFee,
                Price = 15,
            },
            // Not offered in the signup, so it doesn't compete
            new TicketType
            {
                Id = 3,
                Name = "Gammelt gebyr",
                Kind = TicketKind.BankFee,
                Price = 25,
                IsOfferedInSignup = false,
            }
        );
        db.ParticipantTickets.AddRange(
            new ParticipantTicket { ParticipantId = 1, TicketTypeId = 1 },
            new ParticipantTicket { ParticipantId = 2, TicketTypeId = 1 },
            new ParticipantTicket { ParticipantId = 3, TicketTypeId = 2 }
        );
        // The organizer areas and countries are the seeded ones; one area gets an English name
        (await db.OrganizerAreas.SingleAsync(area => area.Id == OrganizerAreaIds.ScenarioAuthorId, Ct)).NameEnglish =
            "Scenario writer";
        db.Activities.AddRange(
            new Activity
            {
                Id = 7,
                Title = "Brætspil",
                TitleEnglish = "Board game",
                Type = ActivityType.BoardGame,
                IsHidden = true,
            },
            new Activity
            {
                Id = 3,
                Title = "Scenarie",
                TitleEnglish = "Scenario",
                Type = ActivityType.Scenario,
            },
            new Activity
            {
                Id = 4,
                Title = "Quest",
                Type = ActivityType.Quest,
            },
            new Activity
            {
                Id = 5,
                Title = "Junior",
                Type = ActivityType.Junior,
            }
        );
        await db.SaveChangesAsync(Ct);

        var main = Value(await Signup(db, OnTime).GetConfig("main", Ct));

        Assert.Equal(1, (int)main["current_financial_support"]!);
        Assert.Equal(1, (int)main["current_junior_participants"]!);
        Assert.False((bool)main["junior_closed"]!);
        Assert.Equal(1, (int)main["current_bus_tickets"]!);
        Assert.Equal(15, (int)main["bank_fee"]!);
        var autocomplete = main["autocomplete"]!;
        var areas = autocomplete["organizer_categories"]!.AsObject();
        Assert.Equal(
            """{"en":"Scenario writer","da":"Scenarieforfatter","id":1}""",
            areas["1"]!.ToJsonString(SignupFormJson.Storage)
        );
        Assert.Equal(
            """{"en":null,"da":"Brætspilsdesigner","id":2}""",
            areas["2"]!.ToJsonString(SignupFormJson.Storage)
        );
        Assert.Equal(["1", "2", "3"], areas.Take(3).Select(entry => entry.Key));
        var countries = autocomplete["countries"]!.AsObject();
        Assert.Equal(
            """{"en":"Denmark","da":"Danmark","code":"DK"}""",
            countries["DK"]!.ToJsonString(SignupFormJson.Storage)
        );
        // By code
        var codes = countries.Select(entry => entry.Key).ToList();
        Assert.True(codes.IndexOf("DK") < codes.IndexOf("SE"));
        // The retired own-game field must not expose the old list, including hidden titles.
        Assert.Null(autocomplete["game_titles"]);
    }

    [Fact]
    public async Task Main_HasNoBankFee_WhenTwoTypesAreOffered()
    {
        using var db = await FormAsync();
        db.TicketTypes.AddRange(
            new TicketType
            {
                Id = 1,
                Name = "Gebyr",
                Kind = TicketKind.BankFee,
                Price = 15,
            },
            new TicketType
            {
                Id = 2,
                Name = "Gebyr 2",
                Kind = TicketKind.BankFee,
                Price = 20,
            }
        );
        await db.SaveChangesAsync(Ct);

        Assert.Null(Value(await Signup(db, OnTime).GetConfig("main", Ct))["bank_fee"]);
    }

    [Theory]
    [InlineData(69, false)]
    [InlineData(70, true)]
    [InlineData(71, true)]
    public void JuniorClosed_IsTheTicketsPlusTheReserve(int juniors, bool closed)
    {
        var main = SignupPublicContent.MainConfig(MainConfig, new() { JuniorParticipantCount = juniors });

        Assert.Equal(closed, (bool)main["junior_closed"]!);
    }

    [Fact]
    public void JuniorClosed_CountsAMissingOrTextLimitLikePhp()
    {
        // PHP adds the settings as numbers: "60" is 60, a missing one is 0
        var texts = SignupPublicContent.MainConfig(
            """{"max_junior_tickets":"60","max_junior_reserve":"10"}""",
            new() { JuniorParticipantCount = 69 }
        );
        var missing = SignupPublicContent.MainConfig("{}", new() { JuniorParticipantCount = 0 });

        Assert.False((bool)texts["junior_closed"]!);
        Assert.True((bool)missing["junior_closed"]!);
    }

    [Fact]
    public void Main_HasNullDates_AndNoJuniorTime_WhileTheyArentConfigured()
    {
        var main = SignupPublicContent.MainConfig("{}", new());

        Assert.Null(main["signup_end"]);
        Assert.Null(main["paybyday"]);
        Assert.Null(main["con_start"]);
        Assert.False((bool)main["junior_signup_open"]!);
        Assert.Equal("""{"junior_signup_time":null}""", main["text_replacement"]!.ToJsonString());
    }

    [Theory]
    // PHP date('M jS \a\t g:i a') and date('j/n \k\l. G:i')
    [InlineData(2027, 1, 15, 10, 0, "Jan 15th at 10:00 am", "15/1 kl. 10:00")]
    [InlineData(2027, 2, 1, 19, 5, "Feb 1st at 7:05 pm", "1/2 kl. 19:05")]
    [InlineData(2027, 3, 2, 12, 0, "Mar 2nd at 12:00 pm", "2/3 kl. 12:00")]
    [InlineData(2027, 4, 3, 0, 30, "Apr 3rd at 12:30 am", "3/4 kl. 0:30")]
    [InlineData(2027, 5, 11, 9, 0, "May 11th at 9:00 am", "11/5 kl. 9:00")]
    [InlineData(2027, 6, 12, 9, 0, "Jun 12th at 9:00 am", "12/6 kl. 9:00")]
    [InlineData(2027, 7, 13, 9, 0, "Jul 13th at 9:00 am", "13/7 kl. 9:00")]
    [InlineData(2027, 8, 21, 23, 59, "Aug 21st at 11:59 pm", "21/8 kl. 23:59")]
    [InlineData(2027, 9, 22, 9, 0, "Sep 22nd at 9:00 am", "22/9 kl. 9:00")]
    [InlineData(2027, 12, 23, 9, 0, "Dec 23rd at 9:00 am", "23/12 kl. 9:00")]
    public void TheJuniorSignupTime_IsWrittenLikePhp(
        int year,
        int month,
        int day,
        int hour,
        int minute,
        string english,
        string danish
    )
    {
        var time = new DateTime(year, month, day, hour, minute, 0);

        Assert.Equal(english, SignupPublicContent.EnglishSignupTime(time));
        Assert.Equal(danish, SignupPublicContent.DanishSignupTime(time));
    }

    [Theory]
    [InlineData("21", 21)]
    [InlineData("\"21\"", 21)]
    [InlineData("\"abc\"", 0)]
    [InlineData("2.5", 0)]
    [InlineData("null", 0)]
    [InlineData("[1]", 0)]
    public void NumberOf_ReadsAConfigNumberLikePhp(string json, int expected)
    {
        Assert.Equal(expected, SignupPublicContent.NumberOf(JsonNode.Parse(json)));
    }

    // --- Food (getFood, main's model) ---

    [Fact]
    public async Task Food_ListsTheServingsWithTheirActiveFoodTypes()
    {
        using var db = CreateDbContext();
        var breakfast = new FoodType
        {
            Id = 1,
            Name = "Morgenmad",
            NameEnglish = "Breakfast",
            Price = 40m,
            MealPeriod = MealPeriod.Breakfast,
        };
        var vegan = new FoodType
        {
            Id = 3,
            Name = "Vegansk aftensmad",
            NameEnglish = "Vegan dinner",
            Price = 62.5m,
            MealPeriod = MealPeriod.Dinner,
            Diet = FoodDiet.Vegan,
            DescriptionDanish = "Dagens veganske menu",
            DescriptionEnglish = "Today’s vegan menu",
        };
        var dinner = new FoodType
        {
            Id = 2,
            Name = "Aftensmad",
            NameEnglish = "Dinner",
            Price = 60m,
            MealPeriod = MealPeriod.Dinner,
        };
        // Deleted in main's food pages: hidden, like an the previous system food type with hidden
        var removed = new FoodType
        {
            Id = 4,
            Name = "Gammel",
            NameEnglish = "Old",
            Price = 10m,
            IsActive = false,
            MealPeriod = MealPeriod.Lunch,
        };
        var staffOnly = new FoodType
        {
            Id = 5,
            Name = "Skjult",
            NameEnglish = "Hidden",
            Price = 62.5m,
            MealPeriod = MealPeriod.Dinner,
            IsOfferedInSignup = false,
        };
        db.FoodServings.AddRange(
            new FoodServing
            {
                Id = 1,
                Date = new DateOnly(2027, 3, 25),
                MealPeriod = MealPeriod.Dinner,
                StartsAt = new TimeOnly(17, 0),
                EndsAt = new TimeOnly(19, 0),
                FoodTypes = [vegan, dinner, staffOnly],
            },
            new FoodServing
            {
                Id = 2,
                Date = new DateOnly(2027, 3, 25),
                MealPeriod = MealPeriod.Breakfast,
                StartsAt = new TimeOnly(7, 0),
                EndsAt = new TimeOnly(9, 0),
                FoodTypes = [breakfast],
            },
            new FoodServing
            {
                Id = 3,
                Date = new DateOnly(2027, 3, 24),
                MealPeriod = MealPeriod.Lunch,
                StartsAt = new TimeOnly(12, 0),
                EndsAt = new TimeOnly(13, 0),
                FoodTypes = [removed],
            }
        );
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        var food = Value(await Signup(db, OnTime).GetFood(Ct));

        Assert.Equal([2, 1], food.Select(serving => serving.Id));
        Assert.Equal([2, 3], food[1].FoodTypes.Select(type => type.Id));
        var veganDto = food[1].FoodTypes[1];
        Assert.Equal(
            ("Vegansk aftensmad", "Vegan dinner", 62.5m, FoodDiet.Vegan),
            (veganDto.Name.Danish, veganDto.Name.English, veganDto.Price, veganDto.Diet)
        );
        Assert.Equal("Dagens veganske menu", veganDto.Description?.Danish);
        Assert.Equal("Today’s vegan menu", veganDto.Description?.English);
        Assert.Equal((MealPeriod.Breakfast, new TimeOnly(7, 0)), (food[0].MealPeriod, food[0].StartsAt));
    }

    // --- Activities (getActivities) ---

    private static async Task<FastasysDbContext> ActivitiesAsync()
    {
        var db = await FormAsync();
        db.Activities.AddRange(
            new Activity
            {
                Id = 1,
                Title = "Æblekrig",
                TitleEnglish = "Apple war",
                ContentWarningsDanish = "Mørke",
                ContentWarningsEnglish = "Darkness",
                Type = ActivityType.Scenario,
                GameMastersPerTeam = 1,
                MinAge = 15,
                MaxAge = 17,
                WordPressId = 42,
                PlayerLanguage = ActivityLanguage.DanishAndEnglish,
                GameMasterLanguage = ActivityLanguage.English,
                MaxSignups = 2,
                MaxPlayersPerTeam = 5,
                IsTimeExclusive = true,
                CanSignUp = true,
            },
            new Activity
            {
                Id = 2,
                Title = "Bordspil",
                Type = ActivityType.BoardGame,
                GameMastersPerTeam = 0,
                IsTimeExclusive = false,
                CanSignUp = false,
            },
            new Activity
            {
                Id = 3,
                Title = "Skjult",
                Type = ActivityType.Scenario,
                IsHidden = true,
            },
            new Activity
            {
                Id = 4,
                Title = "System",
                Type = ActivityType.System,
            }
        );
        db.Schedules.AddRange(
            // Thursday 25 March 20:00-23:00 Danish time (UTC+1)
            new Schedule
            {
                Id = 10,
                ActivityId = 1,
                StartTime = Utc(2027, 3, 25, 19),
                EndTime = Utc(2027, 3, 25, 22),
            },
            // Friday 26 March 01:00 Danish time: before day_cutoff (4), so listed on Thursday
            new Schedule
            {
                Id = 11,
                ActivityId = 2,
                StartTime = Utc(2027, 3, 26, 0),
                EndTime = Utc(2027, 3, 26, 2),
            },
            // Thursday at the same time as 10, ending at the same time: sorted by the Danish title, Æ last (strcmp)
            new Schedule
            {
                Id = 12,
                ActivityId = 2,
                StartTime = Utc(2027, 3, 25, 19),
                EndTime = Utc(2027, 3, 25, 22),
            },
            // Thursday at the same start, ending earlier: before both
            new Schedule
            {
                Id = 13,
                ActivityId = 1,
                StartTime = Utc(2027, 3, 25, 19),
                EndTime = Utc(2027, 3, 25, 21),
            },
            // Cancelled, of a hidden activity, of a system activity: not offered
            new Schedule
            {
                Id = 14,
                ActivityId = 1,
                StartTime = Utc(2027, 3, 26, 9),
                EndTime = Utc(2027, 3, 26, 12),
                CancelledAt = DateTimeOffset.UtcNow,
            },
            new Schedule
            {
                Id = 15,
                ActivityId = 3,
                StartTime = Utc(2027, 3, 26, 9),
                EndTime = Utc(2027, 3, 26, 12),
            },
            new Schedule
            {
                Id = 16,
                ActivityId = 4,
                StartTime = Utc(2027, 3, 26, 9),
                EndTime = Utc(2027, 3, 26, 12),
            },
            // Sunday 28 March 03:30 summer time (01:30 UTC), after the clocks went forward: still Saturday's night
            new Schedule
            {
                Id = 17,
                ActivityId = 1,
                StartTime = Utc(2027, 3, 28, 1, 30),
                EndTime = Utc(2027, 3, 28, 4),
            }
        );
        db.Participants.AddRange(
            Participant(1),
            Participant(2),
            Participant(3),
            Participant(4, p => p.IsAnnulled = true)
        );
        db.ScheduleSignups.AddRange(
            new ScheduleSignup
            {
                ParticipantId = 1,
                ScheduleId = 10,
                Role = RunSeatRole.Player,
                Priority = 1,
            },
            new ScheduleSignup
            {
                ParticipantId = 2,
                ScheduleId = 10,
                Role = RunSeatRole.Player,
                Priority = 2,
            },
            // A game master's wish isn't counted
            new ScheduleSignup
            {
                ParticipantId = 3,
                ScheduleId = 10,
                Role = RunSeatRole.GameMaster,
                Priority = 0,
            },
            // Neither is an annulled participant's wish: the previous system counted it (agreed deviation)
            new ScheduleSignup
            {
                ParticipantId = 4,
                ScheduleId = 10,
                Role = RunSeatRole.Player,
                Priority = 1,
            }
        );
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        return db;
    }

    [Fact]
    public async Task Activities_LeavesOutHiddenAndSystemActivities_AndSendsTheirFields()
    {
        using var db = await ActivitiesAsync();

        var result = Value(await Signup(db, OnTime).GetActivities(Ct));

        Assert.Equal([1, 2], result.Activities.Select(activity => activity.Id));
        var scenario = result.Activities[0];
        Assert.Equal(
            new SignupActivityDto(
                1,
                ActivityType.Scenario,
                new SignupTexts { English = "Apple war", Danish = "Æblekrig" },
                new SignupTexts { English = "", Danish = "" },
                CanSignUp: true,
                IsTimeExclusive: true,
                HasGameMasters: true,
                MinAge: 15,
                WordPressId: 42,
                ActivityLanguage.DanishAndEnglish,
                ActivityLanguage.English,
                MaxSignups: 2,
                MaxPlayersPerTeam: 5,
                new SignupTexts { English = "Darkness", Danish = "Mørke" },
                MaxAge: 17
            ),
            scenario
        );
        Assert.Null(result.Activities[1].MaxAge);
        Assert.False(result.Activities[1].HasGameMasters);
        Assert.False(result.Activities[1].CanSignUp);
    }

    [Fact]
    public async Task Activities_ListsTheRunsByConventionDayInDisplayOrder()
    {
        using var db = await ActivitiesAsync();

        var runs = Value(await Signup(db, OnTime).GetActivities(Ct)).Runs;

        Assert.Equal([13, 12, 10, 11, 17], runs.Select(run => run.Id));
        Assert.Equal(
            [
                new DateOnly(2027, 3, 25),
                new DateOnly(2027, 3, 25),
                new DateOnly(2027, 3, 25),
                new DateOnly(2027, 3, 25),
                new DateOnly(2027, 3, 27),
            ],
            runs.Select(run => run.Day)
        );
        Assert.Equal([0, 0, 2, 0, 0], runs.Select(run => run.PlayerSignups));
        Assert.Equal(Utc(2027, 3, 25, 19), runs[2].StartsAt);
        Assert.Equal(DateTimeKind.Utc, runs[2].StartsAt.Kind);
    }

    [Theory]
    // Danish wall-clock hour of the start → the convention day, with day_cutoff 4
    [InlineData(2027, 3, 25, 8, 0, 4, 25)]
    [InlineData(2027, 3, 26, 2, 59, 4, 25)]
    [InlineData(2027, 3, 26, 3, 0, 4, 26)]
    // Midnight Danish time belongs to the evening before
    [InlineData(2027, 3, 25, 23, 0, 4, 25)]
    // No cutoff: the date it starts on
    [InlineData(2027, 3, 26, 0, 30, 0, 26)]
    // Summer time from 28 March 02:00 (UTC+2): 01:59 UTC is 03:59, still the night before
    [InlineData(2027, 3, 28, 1, 59, 4, 27)]
    [InlineData(2027, 3, 28, 2, 0, 4, 28)]
    public void ConventionDay_UsesDanishTimeAndTheCutoff(
        int year,
        int month,
        int day,
        int hourUtc,
        int minuteUtc,
        int cutoff,
        int expectedDay
    )
    {
        Assert.Equal(
            new DateOnly(2027, 3, expectedDay),
            SignupPublicContent.ConventionDay(
                new DateTime(year, month, day, hourUtc, minuteUtc, 0, DateTimeKind.Utc),
                cutoff
            )
        );
    }

    [Fact]
    public async Task Activities_HaveNoCutoff_WithoutTheActivitiesConfig()
    {
        // PHP compares the hour with a missing day_cutoff (null) as with 0
        using var db = await ActivitiesAsync();
        db.SignupConfigModules.Remove(
            await db.SignupConfigModules.SingleAsync(module => module.Key == "activities", Ct)
        );
        await db.SaveChangesAsync(Ct);

        var runs = Value(await Signup(db, OnTime).GetActivities(Ct)).Runs;

        Assert.Equal(new DateOnly(2027, 3, 26), runs.Single(run => run.Id == 11).Day);
    }

    // --- Wear (getWear) ---

    [Fact]
    public async Task Wear_ListsTheTypesWithPricesVariantsAndImages()
    {
        using var db = CreateDbContext();
        // Ids 1-19 are the seeded sizes
        db.WearAttributes.AddRange(
            new WearAttribute
            {
                Id = 101,
                Kind = WearAttributeKind.Size,
                NameDanish = "M",
                NameEnglish = "M",
                Position = 2,
            },
            new WearAttribute
            {
                Id = 102,
                Kind = WearAttributeKind.Size,
                NameDanish = "S",
                NameEnglish = "S",
                Position = 1,
            },
            new WearAttribute
            {
                Id = 120,
                Kind = WearAttributeKind.Color,
                NameDanish = "Sort",
                NameEnglish = "Black",
                Position = 1,
            },
            new WearAttribute
            {
                Id = 121,
                Kind = WearAttributeKind.Model,
                NameDanish = "Dame",
                NameEnglish = "Women",
                Position = 1,
            }
        );
        db.WearTypes.AddRange(
            new WearType
            {
                Id = 2,
                NameDanish = "Hættetrøje",
                NameEnglish = "Hoodie",
                Position = 1,
                IsRequired = true,
            },
            new WearType
            {
                Id = 1,
                NameDanish = "T-shirt",
                NameEnglish = "T-shirt",
                DescriptionDanish = "Bomuld",
                DescriptionEnglish = "Cotton",
                Position = 2,
                MaxOrder = 3,
            }
        );
        db.WearPrices.AddRange(
            new WearPrice
            {
                Id = 2,
                WearTypeId = 1,
                ParticipantCategoryId = ParticipantCategory.OrganizerId,
                Price = 100,
            },
            new WearPrice
            {
                Id = 1,
                WearTypeId = 1,
                ParticipantCategoryId = ParticipantCategory.ParticipantId,
                Price = 150,
            }
        );
        db.WearVariantAttributes.AddRange(
            new WearVariantAttribute
            {
                WearTypeId = 1,
                Variant = 1,
                AttributeId = 101,
            },
            new WearVariantAttribute
            {
                WearTypeId = 1,
                Variant = 0,
                AttributeId = 101,
            },
            new WearVariantAttribute
            {
                WearTypeId = 1,
                Variant = 0,
                AttributeId = 102,
            },
            new WearVariantAttribute
            {
                WearTypeId = 1,
                Variant = 0,
                AttributeId = 120,
            },
            new WearVariantAttribute
            {
                WearTypeId = 1,
                Variant = 0,
                AttributeId = 121,
            }
        );
        db.WearImages.AddRange(
            new WearImage
            {
                Id = 5,
                FileName = "a.png",
                ContentType = "image/png",
                Data = [1],
            },
            new WearImage
            {
                Id = 6,
                FileName = "b.png",
                ContentType = "image/png",
                Data = [2],
            }
        );
        db.WearImageLinks.AddRange(
            new WearImageLink
            {
                Id = 1,
                WearImageId = 6,
                WearTypeId = 1,
                AttributeId = 121,
            },
            new WearImageLink
            {
                Id = 2,
                WearImageId = 6,
                WearTypeId = 1,
                AttributeId = 120,
            },
            new WearImageLink
            {
                Id = 3,
                WearImageId = 5,
                WearTypeId = 1,
                AttributeId = null,
            }
        );
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        var wear = Value(await Signup(db, OnTime).GetWear(Ct));

        Assert.Equal([1, 2], wear.Select(type => type.Id));
        var shirt = wear[0];
        Assert.Equal(
            ("T-shirt", "Cotton", "Bomuld", 2, 3, false),
            (
                shirt.Name.English,
                shirt.Description.English,
                shirt.Description.Danish,
                shirt.Position,
                shirt.MaxOrder,
                shirt.IsRequired
            )
        );
        Assert.Equal(
            [
                new SignupWearPriceDto(ParticipantCategory.ParticipantId, 150),
                new SignupWearPriceDto(ParticipantCategory.OrganizerId, 100),
            ],
            shirt.Prices
        );
        Assert.Equal([0, 1], shirt.Variants.Select(variant => variant.Variant));
        // The previous system's order of the kinds: model, design, color, size; the attributes by position
        Assert.Equal(
            [WearAttributeKind.Model, WearAttributeKind.Color, WearAttributeKind.Size],
            shirt.Variants[0].Kinds.Select(kind => kind.Kind)
        );
        Assert.Equal([102, 101], shirt.Variants[0].Kinds[2].Attributes.Select(attribute => attribute.Id));
        Assert.Equal("Black", shirt.Variants[0].Kinds[1].Attributes[0].Name.English);
        Assert.Equal([5, 6], shirt.Images.Select(image => image.Id));
        Assert.True(shirt.Images[0].IsForAll);
        Assert.Empty(shirt.Images[0].AttributeIds);
        Assert.False(shirt.Images[1].IsForAll);
        // Sorted by id, whatever order they were linked in
        Assert.Equal([120, 121], shirt.Images[1].AttributeIds);
        Assert.True(wear[1].IsRequired);
        Assert.Empty(wear[1].Variants);
    }

    [Fact]
    public async Task AWearImage_CanBeRead_OnlyWhenAWearTypeShowsIt()
    {
        // The previous system's uploads were all public; Fastasys's are behind login, except the ones the signup shows
        using var db = CreateDbContext();
        db.WearImages.AddRange(
            new WearImage
            {
                Id = 5,
                FileName = "a.png",
                ContentType = "image/png",
                Data = [1, 2, 3],
            },
            new WearImage
            {
                Id = 6,
                FileName = "b.png",
                ContentType = "image/png",
                Data = [4],
            }
        );
        db.WearImageLinks.Add(
            new WearImageLink
            {
                Id = 1,
                WearImageId = 5,
                WearTypeId = 1,
            }
        );
        await db.SaveChangesAsync(Ct);

        var shown = Assert.IsType<FileContentResult>(await Signup(db, OnTime).GetWearImage(5, Ct));

        Assert.Equal([1, 2, 3], shown.FileContents);
        Assert.Equal("image/png", shown.ContentType);
        Assert.IsType<NotFoundObjectResult>(await Signup(db, OnTime).GetWearImage(6, Ct));
        Assert.IsType<NotFoundObjectResult>(await Signup(db, OnTime).GetWearImage(7, Ct));
    }

    // --- Access: anonymous, CORS, request limits ---

    [Theory]
    [InlineData("/api/signup/pages")]
    [InlineData("/api/signup/config")]
    [InlineData("/api/signup/food")]
    [InlineData("/api/signup/activities")]
    [InlineData("/api/signup/wear")]
    [InlineData("/api/signup/status")]
    public async Task AnyoneMayRead(string url)
    {
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(url, Ct)).StatusCode);
    }

    [Theory]
    [InlineData("/api/signup/pages/no-such-page")]
    [InlineData("/api/signup/config/no-such-module")]
    [InlineData("/api/signup/wear-images/987654")]
    public async Task AnyoneGetsNotFound_ForWhatIsntThere(string url)
    {
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(url, Ct)).StatusCode);
    }

    [Fact]
    public async Task OnlyTheConfiguredOrigins_GetCors()
    {
        // The previous system allowed every origin (*); only the signup client's configured origins are allowed
        using var app = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("SignupClient:AllowedOrigins:0", "https://tilmelding.example")
        );
        using var client = app.CreateClient();

        async Task<HttpResponseMessage> From(string origin, HttpMethod method)
        {
            var request = new HttpRequestMessage(method, "/api/signup/pages");
            request.Headers.Add("Origin", origin);
            if (method == HttpMethod.Options)
            {
                request.Headers.Add("Access-Control-Request-Method", "GET");
            }

            return await client.SendAsync(request, Ct);
        }

        var allowed = await From("https://tilmelding.example", HttpMethod.Get);
        var preflight = await From("https://tilmelding.example", HttpMethod.Options);
        var other = await From("https://other.example", HttpMethod.Get);

        Assert.Equal("https://tilmelding.example", allowed.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal(HttpStatusCode.NoContent, preflight.StatusCode);
        Assert.Equal("https://tilmelding.example", preflight.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.False(other.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task NoOriginGetsCors_WhenNoneAreConfigured()
    {
        using var client = factory.CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/signup/pages");
        request.Headers.Add("Origin", "https://tilmelding.example");

        var response = await client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    // Sets the address the request comes from, as the proxy's would be
    private sealed class FromAddress(IPAddress address) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) =>
            app =>
            {
                app.Use(
                    (context, nextMiddleware) =>
                    {
                        context.Connection.RemoteIpAddress = address;
                        return nextMiddleware(context);
                    }
                );
                next(app);
            };
    }

    private static async Task<HttpStatusCode[]> ReadAsync(HttpClient client, string? forwardedFor, int times)
    {
        var codes = new HttpStatusCode[times];
        for (var i = 0; i < times; i++)
        {
            var request = new HttpRequestMessage(
                HttpMethod.Get,
                i % 2 == 0 ? "/api/signup/status" : "/api/signup/config"
            );
            if (forwardedFor != null)
            {
                request.Headers.Add("X-Forwarded-For", forwardedFor);
            }

            codes[i] = (await client.SendAsync(request, Ct)).StatusCode;
        }

        return codes;
    }

    [Fact]
    public async Task TheReadEndpoints_ShareALimitPerAddress_Behind_AKnownProxy()
    {
        using var app = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("SignupClient:ReadRequestsPerMinute", "2");
            builder.UseSetting("ForwardedHeaders:KnownNetworks:0", "172.16.0.0/12");
            builder.ConfigureServices(services =>
                services.AddSingleton<IStartupFilter>(new FromAddress(IPAddress.Parse("172.18.0.5")))
            );
        });
        using var client = app.CreateClient();

        var first = await ReadAsync(client, "203.0.113.1", 3);
        var second = await ReadAsync(client, "203.0.113.2", 2);

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], first);
        // Another client behind the same proxy has its own limit
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK], second);
    }

    [Fact]
    public async Task AnUnknownProxysForwardedAddress_IsIgnored()
    {
        // Without its network in ForwardedHeaders:KnownNetworks, the clients share the proxy's address and limit; a
        // client can't get its own limit by sending X-Forwarded-For itself
        using var app = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("SignupClient:ReadRequestsPerMinute", "2");
            builder.ConfigureServices(services =>
                services.AddSingleton<IStartupFilter>(new FromAddress(IPAddress.Parse("172.18.0.5")))
            );
        });
        using var client = app.CreateClient();

        var first = await ReadAsync(client, "203.0.113.1", 2);
        var second = await ReadAsync(client, "203.0.113.2", 1);

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK], first);
        Assert.Equal([HttpStatusCode.TooManyRequests], second);
    }

    [Fact]
    public void TheForwardedAddress_IsTakenFromTheLastProxyOnly()
    {
        var options = new Microsoft.AspNetCore.Builder.ForwardedHeadersOptions();

        SignupClientAccess.ConfigureForwardedHeaders(options, ["172.16.0.0/12", "10.0.0.0/8"]);

        Assert.Equal(1, options.ForwardLimit);
        // Added to the default loopback network
        Assert.Contains(options.KnownIPNetworks, network => network.ToString() == "172.16.0.0/12");
        Assert.Contains(options.KnownIPNetworks, network => network.ToString() == "10.0.0.0/8");
        Assert.Equal(
            Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor
                | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto,
            options.ForwardedHeaders
        );
    }

    private static DateTime Utc(int year, int month, int day, int hour, int minute = 0) =>
        new(year, month, day, hour, minute, 0, DateTimeKind.Utc);

    private static Participant Participant(int id, Action<Participant>? change = null)
    {
        var participant = new Participant
        {
            Id = id,
            FirstName = "Deltager",
            LastName = id.ToString(),
        };
        change?.Invoke(participant);
        return participant;
    }
}
