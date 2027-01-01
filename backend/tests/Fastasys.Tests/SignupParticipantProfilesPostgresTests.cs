using System.Text.Json.Nodes;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Signup.Confirmation;
using Fastasys.ApiService.Modules.Signup.Forms;
using Fastasys.ApiService.Modules.Signup.Public;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Modules.Wear.Contracts;
using Fastasys.ApiService.Services;
using Fastasys.Tests.testHelpers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.Tests;

// Synthetic 2027 ticket prices and representative catalog entries, not a production data export.
// This crosses real owned module writes, price quote, explicit review, confirmation and authenticated reload.
public sealed class SignupParticipantProfilesPostgresTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string Adult = "1986-04-24";
    private const string Youth = "2008-07-14";
    private const string Child = "2014-11-09";
    private static readonly DateOnly Wednesday = new(2027, 3, 24);
    private static readonly ConventionOptions Convention = new()
    {
        Start = Wednesday,
        End = Wednesday.AddDays(5),
        SignupStart = new DateOnly(2027, 2, 1),
        SignupEnd = new DateOnly(2027, 2, 26),
    };
    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2027, 2, 15, 12, 0, 0, TimeSpan.Zero);
    }

    [PostgresTheory]
    [InlineData("Deltager", Adult, false, "all", false, false, false, false, false, 475, new[] { 1 }, "da")]
    [InlineData("Deltager", Youth, false, "all", false, false, false, false, false, 350, new[] { 5 }, "en")]
    [InlineData("Deltager", Adult, true, "all", false, false, false, false, false, 450, new[] { 2, 8 }, "en")]
    [InlineData("Deltager", Youth, true, "all", false, false, false, false, false, 325, new[] { 6, 8 }, "da")]
    [InlineData("Arrangør", Adult, true, "all", true, false, false, false, false, 375, new[] { 3, 8, 11 }, "da")]
    [InlineData("Arrangør", Youth, true, "all", false, false, false, false, false, 200, new[] { 7, 8 }, "en")]
    [InlineData("Deltager", Adult, false, "all", true, false, true, false, false, 925, new[] { 1, 10, 14 }, "da")]
    [InlineData("Deltager", Adult, false, "all", true, true, false, false, false, 975, new[] { 1, 12 }, "en")]
    [InlineData("Deltager", Child, false, "all", true, true, false, false, false, 0, new[] { 4, 13 }, "da")]
    [InlineData("Deltager", Adult, false, "saturday", true, false, false, false, false, 275, new[] { 9, 15 }, "en")]
    [InlineData("Forælder", Adult, false, "none", false, false, false, false, false, 25, new[] { 16 }, "da")]
    [InlineData("Juniordeltager", Child, false, "none", false, false, false, false, false, 250, new[] { 17 }, "en")]
    [InlineData("Juniordeltager", Child, false, "all", true, true, false, false, false, 250, new[] { 4, 13, 17 }, "da")]
    [InlineData("Juniordeltager", Child, false, "none", false, false, false, true, false, 0, new[] { 18 }, "en")]
    [InlineData("Deltager", Adult, false, "all", false, false, false, false, true, 760, new[] { 1 }, "en")]
    [InlineData("Arrangør", Adult, true, "all", false, false, false, false, true, 510, new[] { 3, 8 }, "da")]
    [InlineData("Juniordeltager", Child, false, "all", true, true, false, false, true, 535, new[] { 4, 13, 17 }, "en")]
    public async Task ProfileHasConsistentPriceTicketsAndWishesThroughConfirmationAndReload(string category, string birthDate,
        bool alea, string entrance, bool sleeping, bool family, bool mattress, bool reserve, bool extras, int expected, int[] ticketIds, string lang)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        await Setup(db, reserve ? 60 : 0);
        var participantCategory = category switch
        {
            "Arrangør" => ParticipantCategory.OrganizerId,
            "Juniordeltager" => ParticipantCategory.JuniorId,
            "Forælder" => ParticipantCategory.ParentId,
            _ => ParticipantCategory.ParticipantId,
        };
        var signup = Draft(category, birthDate, alea, entrance, sleeping, family, mattress, extras);
        var controller = SignupModuleTestServices.Create(db, Options.Create(Convention), new Clock(),
            new SignupPasswordGuard(Options.Create(new SignupClientOptions())));
        var (quoteStatus, quote) = Result(await controller.Quote(new SignupQuoteRequestDto(signup, lang, null), Ct));
        Assert.Equal(200, quoteStatus);
        Assert.Equal(expected, quote.Total);
        Assert.Equal(0, quote.Paid);
        Assert.Empty(await db.SignupSubmissions.ToListAsync(Ct));
        var existing = await db.Participants.CountAsync(Ct);
        var (submitStatus, review) = Result(await controller.Submit(new SignupSubmitRequestDto { Signup = signup, Language = lang }, Ct));
        Assert.True(submitStatus == 200, review.Result.Errors.ToJsonString());
        Assert.Equal(expected, review.Result.Total);
        var expectedAdmission = category == "Juniordeltager" ? reserve ? "reserve" : "accepted" : null;
        Assert.Equal(expectedAdmission, review.Result.JuniorAdmission);
        Assert.NotNull(review.Token);
        Assert.Equal(existing, await db.Participants.CountAsync(Ct));
        var (confirmedStatus, confirmed) = Result(await controller.Confirm(new SignupConfirmRequestDto { Token = review.Token }, Ct));
        Assert.True(confirmedStatus == 200, confirmed.Result.Errors.ToJsonString());
        Assert.Equal(expected, confirmed.Result.Total);
        Assert.Equal(expectedAdmission, confirmed.Result.JuniorAdmission);
        Assert.Equal(0, confirmed.Result.Paid);
        Assert.NotNull(confirmed.Info);
        Assert.Equal(existing + 1, await db.Participants.CountAsync(Ct));
        var id = confirmed.Info.Id!.Value;
        var saved = await db.Participants.AsNoTracking().SingleAsync(p => p.Id == id, Ct);
        Assert.Equal(participantCategory, saved.CategoryId);
        Assert.Equal(expected, saved.OriginalPrice);
        Assert.Equal(ticketIds.Order(), await db.ParticipantTickets.AsNoTracking().Where(t => t.ParticipantId == id)
            .Select(t => t.TicketTypeId).OrderBy(n => n).ToArrayAsync(Ct));
        if (category == "Arrangør")
        {
            var area = OrganizerAreaFor(birthDate, extras);
            Assert.Equal(area, saved.OrganizerAreaId);
            Assert.Equal(area is 1 or 2, saved.IsAuthorOrDesigner);
        }
        if (category == "Juniordeltager")
        {
            Assert.Contains("guardian@example.invalid", saved.JuniorContact);
            Assert.Equal(entrance == "none" ? 4 : extras ? 7 : 5, await db.ScheduleSignups.CountAsync(s => s.ParticipantId == id, Ct));
            Assert.Equal(extras ? 2 : 1, await db.ParticipantWearOrders.CountAsync(w => w.ParticipantId == id, Ct));
        }
        else
        {
            Assert.Equal(category == "Forælder" ? 0 : extras ? 3 : 1, await db.ScheduleSignups.CountAsync(s => s.ParticipantId == id, Ct));
        }
        if (extras)
        {
            Assert.Equal(1, await db.ParticipantFoods.CountAsync(f => f.ParticipantId == id, Ct));
            var order = await db.ParticipantWearOrders.AsNoTracking().Include(w => w.Attributes)
                .SingleAsync(w => w.ParticipantId == id && w.WearPriceId != 1, Ct);
            Assert.Equal(1, order.Amount);
            Assert.Equal(20, Assert.Single(order.Attributes).AttributeId);
        }
        var (loadStatus, loaded) = Result(await controller.Load(new SignupLoadRequestDto { Id = id, Password = confirmed.Info.Password }, Ct));
        Assert.Equal(200, loadStatus);
        Assert.Equal(id, loaded.Id);
        Assert.Equal(category, (string?)loaded.Signup["participant"]);
        Assert.Equal("synthetic@example.invalid", (string?)loaded.Signup["email"]);
        Assert.Empty(await db.Payments.ToListAsync(Ct));
        // Independent of the actual provider/mail stack: the same token cannot create a second registration.
        var (repeatStatus, _) = Result(await controller.Confirm(new SignupConfirmRequestDto { Token = review.Token }, Ct));
        Assert.NotEqual(200, repeatStatus);
        Assert.Equal(existing + 1, await db.Participants.CountAsync(Ct));
        if (reserve)
        {
            // Withdrawal of earlier registrations alone is not an explicit offer to a waitlisted participant.
            await db.Participants.Where(p => p.Id != id).ExecuteUpdateAsync(setters => setters.SetProperty(p => p.IsAnnulled, true), Ct);
            signup["practical"]!["fornavn"] = "Edited synthetic reserve";
            var (editStatus, editReview) = Result(await controller.Submit(new SignupSubmitRequestDto
            { Signup = signup, Language = lang, Info = confirmed.Info }, Ct));
            Assert.True(editStatus == 200, editReview.Result.Errors.ToJsonString());
            Assert.Equal(0, editReview.Result.Total);
            var (editConfirmStatus, editConfirmation) = Result(await controller.Confirm(new SignupConfirmRequestDto
            { Token = editReview.Token, Info = confirmed.Info }, Ct));
            Assert.Equal(200, editConfirmStatus);
            Assert.Equal(0, editConfirmation.Result.Total);
            Assert.Equal(18, await db.ParticipantTickets.Where(t => t.ParticipantId == id).Select(t => t.TicketTypeId).SingleAsync(Ct));
            Assert.Empty(await db.Payments.ToListAsync(Ct));
        }
    }

    [PostgresFact]
    public async Task StaffAssignedFreeloaderCannotBecomeANewSelfServeCategoryAndKeepsStaffTicketWhenEditing()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        await Setup(db, 0);
        var participant = new Participant
        {
            FirstName = "Existing synthetic Freeloader",
            Email = "synthetic@example.invalid",
            CategoryId = 5,
            BirthDate = new DateOnly(1986, 4, 24),
            Pronouns = "ask",
            PasswordHash = TestHelper.GetSeedPasswordHash("123456"),
        };
        var staffTicket = Ticket(19, 50, TicketKind.Other);
        staffTicket.IsOfferedInSignup = false;
        db.ParticipantTickets.Add(new ParticipantTicket { Participant = participant, TicketType = staffTicket });
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        var controller = SignupModuleTestServices.Create(db, Options.Create(Convention), new Clock(),
            new SignupPasswordGuard(Options.Create(new SignupClientOptions())));
        var signup = Draft("Freeloader", Adult, false, "all", false, false, false, false);
        var (newStatus, _) = Result(await controller.Submit(new SignupSubmitRequestDto { Signup = signup, Language = "en" }, Ct));
        Assert.NotEqual(200, newStatus);
        var info = new SignupInfoDto { Id = participant.Id, Password = "123456" };
        var (_, loaded) = Result(await controller.Load(new SignupLoadRequestDto { Id = participant.Id, Password = info.Password }, Ct));
        Assert.Equal("Freeloader", (string?)loaded.Signup["participant"]);
        var (reviewStatus, review) = Result(await controller.Submit(new SignupSubmitRequestDto { Signup = signup, Language = "en", Info = info }, Ct));
        Assert.True(reviewStatus == 200, review.Result.Errors.ToJsonString());
        Assert.Equal(525, review.Result.Total);
        var (confirmedStatus, confirmed) = Result(await controller.Confirm(new SignupConfirmRequestDto { Token = review.Token, Info = info }, Ct));
        Assert.Equal(200, confirmedStatus);
        Assert.Equal(525, confirmed.Result.Total);
        Assert.Equal(5, (await db.Participants.AsNoTracking().SingleAsync(Ct)).CategoryId);
        Assert.Equal(new[] { 1, 19 }, await db.ParticipantTickets.AsNoTracking().Select(t => t.TicketTypeId).OrderBy(n => n).ToArrayAsync(Ct));
    }

    private static int OrganizerAreaFor(string birthDate, bool extras) => extras ? 1 : birthDate == Youth ? 2 : 3;

    private static (int, T) Result<T>(ActionResult<T> result)
    {
        var response = Assert.IsAssignableFrom<ObjectResult>(result.Result);
        return (response.StatusCode ?? 200, Assert.IsAssignableFrom<T>(response.Value));
    }

    private static SignupPageDefinition SeedPage(string key)
    {
        var seed = SignupFormSeed.ReadResources("pages").Single(p => p.Key == key);
        return SignupFormJson.ParsePage(SignupFormSeed.PageFromSeed(seed.Key, seed.Json));
    }

    private static SignupItemDefinition Item(string key, string type = "checkbox", bool required = false) =>
        new() { FieldKey = key, Type = type, Required = required };

    private static SignupFormPage Page(string key, int order, string? module, params SignupItemDefinition[] items) => new()
    {
        Key = key,
        Definition = SignupFormJson.Serialize(new SignupPageDefinition
        {
            Order = order,
            Sections = [new SignupSectionDefinition { Items = items },
                .. module is null ? [] : new[] { new SignupSectionDefinition { Module = module } }],
            Advanced = SeedPage(key).Advanced,
        }),
    };

    private static TicketType Ticket(int id, int price, TicketKind kind, TicketAgeGroup age = TicketAgeGroup.All,
        bool alea = false, bool organizer = false, bool family = false, int? day = null) => new()
        {
            Id = id,
            Name = $"Synthetic ticket {id}",
            Price = price,
            Kind = kind,
            AgeGroup = age,
            Day = Wednesday.AddDays(day ?? 0),
            IsAllConvention = day is null,
            IsForAleaMembers = alea,
            IsForOrganizers = organizer,
            IsFastaFamily = family,
            IsOfferedInSignup = true,
        };

    internal static async Task Setup(FastasysDbContext db, int existingJuniors)
    {
        var settings = await db.SignupSettings.SingleAsync(Ct);
        settings.IsOpen = true;
        settings.DatesRevision = 1;
        settings.SignupStart = Convention.SignupStart;
        settings.SignupEnd = Convention.SignupEnd;
        settings.ConventionStart = Convention.Start;
        settings.ConventionEnd = Convention.End;
        settings.JuniorSignupStart = new DateTime(2027, 2, 6, 12, 0, 0);
        foreach (var seed in SignupFormSeed.ReadResources("config").Where(c => c.Key is "main" or "activities"))
            db.SignupConfigModules.Add(new SignupConfigModule { Key = seed.Key, Definition = SignupFormSeed.ConfigFromSeed(seed.Json) });
        var practical = SeedPage("practical").Sections!.SelectMany(s => s.Items ?? []).Where(i => i.FieldKey is not null).ToDictionary(i => i.FieldKey!);
        db.SignupFormPages.AddRange(
            Page("practical", 1, "pronouns", practical["participant"], practical["misc:alea"], Item("fornavn", "text_input", true),
                Item("birthdate", "date", true), Item("email", "email", true), Item("gdpr_accept", "checkbox", true)),
            Page("junior", 2, null, Item("junior:entrance", "checkbox", true), Item("junior:plus"), Item("junior:contact_name", "text_input", true),
                Item("junior:contact_number", "telephone", true), Item("junior:contact_mail", "email", true)),
            Page("organizer", 3, null, Item("work_area", "text_input", true)),
            Page("entry", 4, null, Item("entry:partout"), Item("entry:4"), Item("sleeping:partout"), Item("sleeping:4"),
                Item("sleeping_area:regular"), Item("sleeping_area:family"), Item("misc:mattres")),
            Page("activity", 5, "activities", Item("activity_language:dansk"), Item("activity_language:engelsk")),
            Page("food", 6, "food"), Page("wear", 7, "wear"));
        db.TicketTypes.AddRange(
            Ticket(1, 475, TicketKind.Entrance), Ticket(2, 350, TicketKind.Entrance, alea: true),
            Ticket(3, 225, TicketKind.Entrance, alea: true, organizer: true),
            Ticket(4, 0, TicketKind.Entrance, TicketAgeGroup.Child), Ticket(5, 350, TicketKind.Entrance, TicketAgeGroup.Young),
            Ticket(6, 225, TicketKind.Entrance, TicketAgeGroup.Young, alea: true),
            Ticket(7, 100, TicketKind.Entrance, TicketAgeGroup.Young, alea: true, organizer: true), Ticket(8, 100, TicketKind.AleaMembership),
            Ticket(9, 175, TicketKind.Entrance, day: 3), Ticket(10, 250, TicketKind.Sleeping),
            Ticket(11, 50, TicketKind.Sleeping, organizer: true), Ticket(12, 500, TicketKind.Sleeping, family: true),
            Ticket(13, 0, TicketKind.Sleeping, TicketAgeGroup.Child, family: true), Ticket(14, 200, TicketKind.Mattress),
            Ticket(15, 100, TicketKind.Sleeping, day: 3), Ticket(16, 25, TicketKind.Parent),
            Ticket(17, 250, TicketKind.Junior), Ticket(18, 0, TicketKind.JuniorReserve));
        var regular = new Activity { Id = 1, Title = "Synthetic regular activity", Type = ActivityType.Scenario, MaxPlayersPerTeam = 5, GameMastersPerTeam = 1 };
        var junior = new Activity { Id = 2, Title = "Synthetic Junior activity", Type = ActivityType.Junior, MaxPlayersPerTeam = 5 };
        db.Activities.AddRange(regular, junior);
        for (var i = 0; i < 5; i++)
        {
            var start = new DateTime(2027, 3, 27, 8 + i, 0, 0, DateTimeKind.Utc);
            db.Schedules.Add(new Schedule { Id = i + 10, ActivityId = i == 0 ? regular.Id : junior.Id, StartTime = start, EndTime = start.AddHours(1) });
        }
        db.Activities.AddRange(new Activity { Id = 3, Title = "Synthetic BoardGame", Type = ActivityType.BoardGame, MaxPlayersPerTeam = 5 },
            new Activity { Id = 4, Title = "Synthetic FastaQuest", Type = ActivityType.Quest, MaxPlayersPerTeam = 5 });
        db.Schedules.AddRange(new Schedule { Id = 15, ActivityId = 3, StartTime = new DateTime(2027, 3, 27, 14, 0, 0, DateTimeKind.Utc), EndTime = new DateTime(2027, 3, 27, 15, 0, 0, DateTimeKind.Utc) },
            new Schedule { Id = 16, ActivityId = 4, StartTime = new DateTime(2027, 3, 27, 15, 0, 0, DateTimeKind.Utc), EndTime = new DateTime(2027, 3, 27, 16, 0, 0, DateTimeKind.Utc) });
        var wear = new WearType { Id = 1, NameDanish = "Synthetic Junior shirt", NameEnglish = "Synthetic Junior shirt", IsRequired = true, MaxOrder = 1 };
        db.WearPrices.Add(new WearPrice { Id = 1, WearType = wear, ParticipantCategoryId = ParticipantCategory.JuniorId, Price = 0 });
        var shirt = new WearType { Id = 2, NameDanish = "Synthetic festival shirt", NameEnglish = "Synthetic festival shirt", MaxOrder = 1 };
        var size = new WearAttribute { Id = 20, Kind = WearAttributeKind.Size, NameDanish = "Synthetic size", NameEnglish = "Synthetic size" };
        db.WearPrices.AddRange(new WearPrice { Id = 2, WearType = shirt, ParticipantCategoryId = ParticipantCategory.ParticipantId, Price = 200 },
            new WearPrice { Id = 3, WearType = shirt, ParticipantCategoryId = ParticipantCategory.OrganizerId, Price = 100 });
        db.Add(new WearVariantAttribute { WearType = shirt, Attribute = size });
        var dish = new FoodType { Id = 1, Name = "Synthetic meal", NameEnglish = "Synthetic meal", Price = 85, MealPeriod = MealPeriod.Dinner };
        db.FoodServings.Add(new FoodServing
        {
            Id = 1,
            Date = Wednesday.AddDays(3),
            MealPeriod = MealPeriod.Dinner,
            StartsAt = new TimeOnly(17, 0),
            EndsAt = new TimeOnly(18, 0),
            FoodTypes = [dish]
        });
        db.Participants.AddRange(Enumerable.Range(1, existingJuniors).Select(i => new Participant
        {
            FirstName = $"Existing synthetic Junior {i}",
            CategoryId = ParticipantCategory.JuniorId,
        }));
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
    }

    internal static JsonObject Draft(string category, string birthDate, bool alea, string entrance, bool sleeping, bool family, bool mattress, bool extras)
    {
        var signup = new JsonObject
        {
            ["practical"] = new JsonObject
            {
                ["participant"] = category,
                ["fornavn"] = "Synthetic",
                ["birthdate"] = birthDate,
                ["email"] = "synthetic@example.invalid",
                ["gdpr_accept"] = "on",
                ["pronouns"] = "ask",
                ["misc:alea"] = alea ? "on" : "off",
            },
        };
        if (category == "Arrangør") signup["organizer"] = new JsonObject { ["work_area"] = OrganizerAreaFor(birthDate, extras).ToString(System.Globalization.CultureInfo.InvariantCulture) };
        if (entrance != "none")
        {
            var entry = new JsonObject { [entrance == "all" ? "entry:partout" : "entry:4"] = "on" };
            if (sleeping)
            {
                entry[entrance == "all" ? "sleeping:partout" : "sleeping:4"] = "on";
                entry[family ? "sleeping_area:family" : "sleeping_area:regular"] = "on";
                if (mattress) entry["misc:mattres"] = "on";
            }
            signup["entry"] = entry;
        }
        if (category == "Juniordeltager")
        {
            signup["junior"] = new JsonObject
            {
                ["junior:entrance"] = "on",
                ["junior:plus"] = entrance == "none" ? "off" : "on",
                ["junior:contact_name"] = "Synthetic guardian",
                ["junior:contact_number"] = "12345678",
                ["junior:contact_mail"] = "guardian@example.invalid",
            };
            signup["activity"] = new JsonObject { ["activity:11"] = "1", ["activity:12"] = "2", ["activity:13"] = "3", ["activity:14"] = "4" };
            if (entrance != "none") signup["activity"]!["activity:10"] = "1";
            signup["wear"] = new JsonObject { ["wear_orders"] = new JsonArray(new JsonObject { ["wear_id"] = 1, ["amount"] = 1 }) };
        }
        else if (category != "Forælder") signup["activity"] = new JsonObject { ["activity:10"] = "1" };
        if (extras)
        {
            signup["activity"]!["activity:15"] = "2";
            signup["activity"]!["activity:16"] = "3";
            signup["food"] = new JsonObject { ["food:1"] = "1" };
            if (signup["wear"] is null) signup["wear"] = new JsonObject { ["wear_orders"] = new JsonArray() };
            signup["wear"]!["wear_orders"]!.AsArray().Add(new JsonObject
            { ["wear_id"] = 2, ["amount"] = 1, ["attributes"] = new JsonArray(20) });
        }
        return signup;
    }
}
