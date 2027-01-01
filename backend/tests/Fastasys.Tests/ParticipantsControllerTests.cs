using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.ApiService.Modules.Lodging.Contracts;
using Fastasys.ApiService.Modules.Wear.Contracts;
using System.Security.Claims;
using System.Text.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Participants.Profile;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Modules.Tickets.Entitlements;
using Fastasys.ApiService.Services;
using Fastasys.ApiService.Workflows.Participants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.AspNetCore.Http;
using Fastasys.Tests.testHelpers;
using Microsoft.Extensions.Options;

namespace Fastasys.Tests;

// Pins the previous system behaviour of deltager/visalle, visdeltager, opret, update, ajax/editable, updatenote and delete,
// with the bug fixes agreed on 2026-11-11.
public class ParticipantsControllerTests
{
    private static FastasysDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<FastasysDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        var context = new FastasysDbContext(options);
        // Seeds the participant categories, organizer areas and countries
        context.Database.EnsureCreated();
        return context;
    }

    // Answers "may view activities" (ActivityView) and "may edit participants" (every other policy) without running the
    // real policies
    private sealed class FakeAuthorization(bool canEdit, bool mayViewActivities) : IAuthorizationService
    {
        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object? resource, IEnumerable<IAuthorizationRequirement> requirements) =>
            Result(canEdit);

        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object? resource, string policyName) =>
            Result(policyName == "ActivityView" ? mayViewActivities : canEdit);

        private static Task<AuthorizationResult> Result(bool succeeded) =>
            Task.FromResult(succeeded ? AuthorizationResult.Success() : AuthorizationResult.Failed());
    }

    private static ParticipantsController CreateController(
        FastasysDbContext db,
        bool canEdit = true,
        bool mayViewActivities = false,
        DateOnly? conventionStart = null,
        DateOnly? signupEnd = null,
        ILogger<ParticipantsController>? logger = null) =>
        new(
            db,
            new FakeAuthorization(canEdit, mayViewActivities),
            logger ?? NullLogger<ParticipantsController>.Instance,
            Options.Create(new ConventionOptions { Start = conventionStart, SignupEnd = signupEnd }),
            new SaveParticipant(new InMemoryProfileStore(db), ParticipantModuleTestServices.Resolve<IProfileValidationFacts>(db)),
            new DeleteParticipant(db, ParticipantModuleTestServices.Resolve<IActivityRunWrites>(db), ParticipantModuleTestServices.Resolve<IActivityWishWrites>(db), new ParticipantDocumentTestServices(db), new ParticipantCoreTestServices(db), ParticipantModuleTestServices.Resolve<IHeroParticipantRemoval>(db), ParticipantModuleTestServices.Resolve<ITicketAssignmentWrites>(db), ParticipantModuleTestServices.Resolve<IWearSignupWrites>(db), ParticipantModuleTestServices.Resolve<IPaymentLedgerFacts>(db)),
            ParticipantModuleTestServices.Resolve<IPaymentPriceFacts>(db), ParticipantModuleTestServices.Resolve<ILodgingReadFacts>(db, Options.Create(new ConventionOptions { Start = conventionStart, SignupEnd = signupEnd })), ParticipantModuleTestServices.Resolve<IPaymentLedgerFacts>(db), ParticipantModuleTestServices.Resolve<IWearOrderFacts>(db), ParticipantModuleTestServices.Resolve<IOrganizerAreaFacts>(db), ParticipantModuleTestServices.Resolve<IHeroAvailabilityFacts>(db), ParticipantModuleTestServices.Resolve<IActivityProgrammeFacts>(db), ParticipantModuleTestServices.Resolve<IHeroShiftFacts>(db));

    private static CreateParticipantDto ValidCreate() => new()
    {
        BirthDate = new DateOnly(2001, 2, 3),
        CategoryId = ParticipantCategory.ParticipantId,
        AmountPaid = 450,
        FirstName = "Testa",
        LastName = "Testesen",
        Email = "testa@example.invalid",
        AddressLine1 = "Testvej 1",
        AddressLine2 = "2. th",
        ZipCode = "8000",
        City = "Testby",
        PhoneNumber = "11223344",
        PreferredLanguage = PreferredLanguage.English,
        DesiredActivities = 3,
        DesiredHeroTasks = 2,
        YouthClub = "Testklubben",
    };

    private static UpdateParticipantDto ValidUpdate() => new()
    {
        BirthDate = new DateOnly(2001, 2, 3),
        CategoryId = ParticipantCategory.ParticipantId,
        FirstName = "Testa",
        LastName = "Testesen",
        AddressLine1 = "Testvej 1",
        AddressLine2 = "2. th",
    };

    private static async Task<Participant> AddAsync(FastasysDbContext db, int id, Action<Participant>? setup = null)
    {
        var participant = new Participant { Id = id, FirstName = "Deltager", LastName = id.ToString() };
        setup?.Invoke(participant);
        db.Participants.Add(participant);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();
        return participant;
    }

    private static T Ok<T>(ActionResult<T> result) =>
        Assert.IsAssignableFrom<T>(Assert.IsAssignableFrom<ObjectResult>(result.Result).Value);

    private static JsonElement Json(object? value) => JsonSerializer.SerializeToElement(value);

    [Fact]
    public async Task GetAll_ListsEveryParticipantInIdOrderWithTheirLegalName()
    {
        using var db = CreateDbContext();
        await AddAsync(db, 3, p => { p.FirstName = "Carl"; p.LastName = "C"; p.Nickname = "Kalde"; });
        await AddAsync(db, 1, p => { p.FirstName = "Anna"; p.LastName = "A"; p.IsAnnulled = true; });

        var list = Ok(await CreateController(db).GetAll());

        Assert.Equal([new ParticipantSummaryDto(1, "Anna A"), new ParticipantSummaryDto(3, "Carl C")], list);
    }

    private static SearchParticipantsDto Search(params ParticipantSearchStepDto[] steps) => new(steps, []);

    [Fact]
    public async Task Search_WithoutSearchesListsEveryoneWithTheChosenColumns()
    {
        using var db = CreateDbContext();
        await AddAsync(db, 2, p => { p.FirstName = "Bo"; p.LastName = "B"; p.IsAnnulled = true; p.ActivityLanguages = [ParticipantLanguage.English]; });
        await AddAsync(db, 1, p => { p.FirstName = "Anna"; p.LastName = "A"; p.BirthDate = new DateOnly(2001, 2, 3); });

        var result = Ok(await CreateController(db).Search(new SearchParticipantsDto(null, ["isAnnulled", "country", "birthDate", "activityLanguages"])));

        Assert.Null(result.DirectId);
        Assert.Equal([1, 2], result.Rows.Select(r => r.Id));
        Assert.Equal("Anna A", result.Rows[0].Name);
        Assert.Equal(false, result.Rows[0].Values["isAnnulled"]);
        Assert.Equal("Danmark", result.Rows[0].Values["country"]);
        Assert.Equal(new DateOnly(2001, 2, 3), result.Rows[0].Values["birthDate"]);
        Assert.Equal(new List<ParticipantLanguage> { ParticipantLanguage.English }, result.Rows[1].Values["activityLanguages"]);
    }

    [Fact]
    public async Task Search_ALoneQuickSearchGoesToTheIdOrTheOnlyParticipantFound()
    {
        using var db = CreateDbContext();
        await AddAsync(db, 1, p => { p.FirstName = "Anna"; p.LastName = "Hansen"; });
        await AddAsync(db, 2, p => { p.FirstName = "Anna"; p.LastName = "Jensen"; });
        var controller = CreateController(db);

        Assert.Equal(2, Ok(await controller.Search(Search(new ParticipantSearchStepDto("2", null)))).DirectId);
        Assert.Equal(1, Ok(await controller.Search(Search(new ParticipantSearchStepDto("hansen", null)))).DirectId);
        var two = Ok(await controller.Search(Search(new ParticipantSearchStepDto("anna", null))));
        Assert.Null(two.DirectId);
        Assert.Equal(2, two.Rows.Count);
        // Only a lone quick search goes straight to a participant
        var combined = Ok(await controller.Search(Search(
            new ParticipantSearchStepDto("anna", null),
            new ParticipantSearchStepDto(null, new ParticipantCriteria { LastName = "Hansen" }, SearchLogic.And, SearchCombination.Intersection))));
        Assert.Null(combined.DirectId);
        Assert.Equal([1], combined.Rows.Select(r => r.Id));
    }

    [Fact]
    public async Task Search_CombinesWithThePreviousResultAlsoWithOr()
    {
        // The previous system gave the union for "Begræns" with "Or" (fixed on 2026-11-11)
        using var db = CreateDbContext();
        await AddAsync(db, 1, p => { p.FirstName = "Anna"; p.City = "Aarhus"; });
        await AddAsync(db, 2, p => { p.FirstName = "Bo"; p.City = "Odense"; });
        await AddAsync(db, 3, p => { p.FirstName = "Carl"; p.City = "Vejle"; });

        var result = Ok(await CreateController(db).Search(Search(
            new ParticipantSearchStepDto(null, new ParticipantCriteria { City = "Aarhus" }, SearchLogic.And),
            new ParticipantSearchStepDto(null, new ParticipantCriteria { FirstName = "Anna", City = "Odense" }, SearchLogic.Or, SearchCombination.Intersection))));

        Assert.Equal([1], result.Rows.Select(r => r.Id));
    }

    [Fact]
    public async Task Search_RefusesUnknownColumnsAndMixedSteps()
    {
        using var db = CreateDbContext();
        var controller = CreateController(db);

        Assert.IsType<BadRequestObjectResult>((await controller.Search(new SearchParticipantsDto(null, ["password"]))).Result);
        Assert.IsType<BadRequestObjectResult>((await controller.Search(Search(new ParticipantSearchStepDto("x", new ParticipantCriteria())))).Result);
        Assert.IsType<BadRequestObjectResult>((await controller.Search(Search(new ParticipantSearchStepDto(null, null)))).Result);
    }

    [Fact]
    public async Task Search_UsesUncancelledTeamSeatsRatherThanWishesOrAuthorship()
    {
        await using var db = CreateDbContext();
        await AssertActivitySearch(db);
    }

    [PostgresFact]
    public async Task Search_ActivityAssignmentsTranslateOnPostgres()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        await AssertActivitySearch(db);
    }

    private static async Task AssertActivitySearch(FastasysDbContext db)
    {
        var ct = TestContext.Current.CancellationToken;
        var activity = new Activity { Title = "Synthetic Activity", Type = ActivityType.Quest, IsHidden = true };
        var other = new Activity { Title = "Another Synthetic Activity", Type = ActivityType.BoardGame };
        var first = new Schedule { Activity = activity, StartTime = DateTime.UtcNow, EndTime = DateTime.UtcNow.AddHours(1) };
        var second = new Schedule { Activity = activity, StartTime = DateTime.UtcNow.AddHours(2), EndTime = DateTime.UtcNow.AddHours(3) };
        var cancelled = new Schedule
        {
            Activity = activity,
            StartTime = DateTime.UtcNow.AddHours(4),
            EndTime = DateTime.UtcNow.AddHours(5),
            CancelledAt = DateTimeOffset.UtcNow,
        };
        var otherSchedule = new Schedule { Activity = other, StartTime = DateTime.UtcNow, EndTime = DateTime.UtcNow.AddHours(1) };
        var room = new Room { Name = "Synthetic room" };
        var p1 = new Participant { Id = 1201, FirstName = "Placed twice", CategoryId = ParticipantCategory.ParticipantId };
        var p2 = new Participant { Id = 1202, FirstName = "Actual GM", CategoryId = ParticipantCategory.ParticipantId };
        var p3 = new Participant { Id = 1203, FirstName = "Wish only", CategoryId = ParticipantCategory.ParticipantId };
        var p4 = new Participant { Id = 1204, FirstName = "Cancelled only", CategoryId = ParticipantCategory.ParticipantId };
        var p5 = new Participant { Id = 1205, FirstName = "Author only", CategoryId = ParticipantCategory.ParticipantId, GameActivity = activity };

        static Run Team(Schedule schedule, Room room, params (Participant Person, RunSeatRole Role)[] places)
        {
            var run = new Run { Schedule = schedule, Room = room, Number = 1 };
            for (var index = 0; index < places.Length; index++)
            {
                run.Seats.Add(new RunSeat { SeatNumber = index + 1, Role = places[index].Role, Participant = places[index].Person });
            }
            return run;
        }

        db.AddRange(
            Team(first, room, (p1, RunSeatRole.Player), (p2, RunSeatRole.GameMaster)),
            Team(second, room, (p1, RunSeatRole.Player)),
            Team(cancelled, room, (p4, RunSeatRole.Player)),
            Team(otherSchedule, room, (p3, RunSeatRole.Player)),
            new ScheduleSignup { Participant = p3, Schedule = first, Role = RunSeatRole.Player, Priority = 1 },
            p5);
        await db.SaveChangesAsync(ct);
        var viewer = CreateController(db);
        var withActivityAccess = CreateController(db, canEdit: false, mayViewActivities: true);
        var filter = new ParticipantSearchStepDto(null, new ParticipantCriteria { ActivityId = activity.Id });

        Assert.IsType<ForbidResult>((await viewer.Search(Search(filter))).Result);
        Assert.Empty(Ok(await viewer.GetOptions()).Activities);
        Assert.Contains(Ok(await withActivityAccess.GetOptions()).Activities, option => option.Id == activity.Id);
        Assert.DoesNotContain(Ok(await withActivityAccess.GetOptions()).Games, option => option.Id == activity.Id);
        var search = Ok(await withActivityAccess.Search(Search(filter)));
        Assert.Null(search.DirectId);
        Assert.Equal([p1.Id, p2.Id], search.Rows.Select(row => row.Id));
        var combined = Ok(await withActivityAccess.Search(Search(filter,
            new ParticipantSearchStepDto(null, new ParticipantCriteria { ActivityId = other.Id }, SearchLogic.And, SearchCombination.Union))));
        Assert.Equal([p1.Id, p2.Id, p3.Id], combined.Rows.Select(row => row.Id));
        Assert.Empty(Ok(await withActivityAccess.Search(Search(
            new ParticipantSearchStepDto(null, new ParticipantCriteria { ActivityId = int.MaxValue })))).Rows);
        Assert.IsType<BadRequestObjectResult>((await withActivityAccess.Search(Search(
            new ParticipantSearchStepDto(null, new ParticipantCriteria { Game = "Historical author only" })))).Result);
        Assert.IsType<BadRequestObjectResult>((await withActivityAccess.Search(Search(
            new ParticipantSearchStepDto(null, new ParticipantCriteria { ActivityId = -1 })))).Result);
    }

    [Fact]
    public async Task Search_NoteColumnsAreOnlyForEditors()
    {
        // The previous system let its Read-only role add the notes to the list (fixed with the participant page)
        using var db = CreateDbContext();
        await AddAsync(db, 1, p => p.AdminNote = "Intern");

        var viewer = await CreateController(db, canEdit: false).Search(new SearchParticipantsDto(null, ["adminNote"]));
        var editor = Ok(await CreateController(db).Search(new SearchParticipantsDto(null, ["adminNote"])));

        Assert.IsType<ForbidResult>(viewer.Result);
        Assert.Equal("Intern", editor.Rows[0].Values["adminNote"]);
    }

    [Fact]
    public async Task Create_GivesTheLowestFreeId()
    {
        using var db = CreateDbContext();
        await AddAsync(db, 1);
        await AddAsync(db, 2);
        await AddAsync(db, 4);

        var created = Ok(await CreateController(db).Create(ValidCreate()));

        Assert.Equal(3, created.Id);
    }

    [Fact]
    public async Task Create_StoresTheFormFieldsWithRegistrationDefaults()
    {
        using var db = CreateDbContext();
        var before = DateTime.UtcNow;

        var created = Ok(await CreateController(db).Create(ValidCreate() with { PhoneNumber = "+4511223344", Email = " testa@example.invalid " }));

        var stored = await db.Participants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal("Testa", stored.FirstName);
        Assert.Equal("Testvej 1", stored.AddressLine1);
        Assert.Equal("2. th", stored.AddressLine2);
        Assert.Equal(new DateOnly(2001, 2, 3), stored.BirthDate);
        Assert.Equal(450, stored.AmountPaid);
        Assert.Equal(PreferredLanguage.English, stored.PreferredLanguage);
        // Normalized like Deltagere::insert (with the +45 fix)
        Assert.Equal("11223344", stored.PhoneNumber);
        Assert.Equal("testa@example.invalid", stored.Email);
        // Defaults of the deltagere columns
        Assert.Equal("DK", stored.CountryCode);
        Assert.Equal([ParticipantLanguage.Danish], stored.ActivityLanguages);
        Assert.Equal("none", stored.Pronouns);
        Assert.False(stored.IsAnnulled);
        // created, updated and signed_up are all set to now
        Assert.True(stored.CreatedAt >= before);
        Assert.Equal(stored.CreatedAt, stored.UpdatedAt);
        Assert.Equal(stored.CreatedAt, stored.SignedUpAt);
        Assert.Equal("Danmark", created.CountryName);
        Assert.Equal("Deltager", created.CategoryName);
    }

    [Fact]
    public async Task Create_SavesLandArrangoeromraadeScenarieAndLanguages()
    {
        // The previous system's create form ignores these four fields (fixed on 2026-11-11)
        using var db = CreateDbContext();
        var game = new Activity { Title = "Et brætspil", Type = ActivityType.BoardGame };
        db.Activities.Add(game);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var created = Ok(await CreateController(db).Create(ValidCreate() with
        {
            CountryCode = "SE",
            OrganizerAreaId = OrganizerAreaIds.BoardGameDesignerId,
            GameActivityId = game.Id,
            ActivityLanguages = [ParticipantLanguage.English, ParticipantLanguage.Scandinavian],
        }));

        Assert.Equal("Sverige", created.CountryName);
        Assert.Equal("Brætspilsdesigner", created.Details!.OrganizerAreaName);
        Assert.Equal("Et brætspil", created.Details.GameActivityTitle);
        Assert.Equal([ParticipantLanguage.English, ParticipantLanguage.Scandinavian], created.Details.ActivityLanguages);
    }

    [Fact]
    public async Task Create_WithoutLanguagesOrCountry_GetsDanskAndDanmark()
    {
        using var db = CreateDbContext();

        var created = Ok(await CreateController(db).Create(ValidCreate() with { CountryCode = null, ActivityLanguages = [] }));

        Assert.Equal("DK", created.CountryCode);
        Assert.Equal([ParticipantLanguage.Danish], created.Details!.ActivityLanguages);
    }

    [Fact]
    public async Task Create_RefusesUnknownCountryAreaGameOrLanguage()
    {
        using var db = CreateDbContext();
        var quest = new Activity { Title = "En quest", Type = ActivityType.Quest };
        db.Activities.Add(quest);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var controller = CreateController(db);

        Assert.IsType<BadRequestObjectResult>((await controller.Create(ValidCreate() with { CountryCode = "XX" })).Result);
        Assert.IsType<BadRequestObjectResult>((await controller.Create(ValidCreate() with { OrganizerAreaId = 999 })).Result);
        // The forms only offer scenarios and board games
        Assert.IsType<BadRequestObjectResult>((await controller.Create(ValidCreate() with { GameActivityId = quest.Id })).Result);
        Assert.IsType<BadRequestObjectResult>((await controller.Create(ValidCreate() with { ActivityLanguages = [(ParticipantLanguage)9] })).Result);
        Assert.Empty(db.Participants);
    }

    [Fact]
    public async Task Update_SavesLandArrangoeromraadeAndScenarie()
    {
        // The previous system's edit form ignores these three fields (fixed on 2026-11-11)
        using var db = CreateDbContext();
        var scenario = new Activity { Title = "Et scenarie", Type = ActivityType.Scenario };
        db.Activities.Add(scenario);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        await AddAsync(db, 1, p => p.OrganizerAreaId = OrganizerAreaIds.ScenarioAuthorId);
        var controller = CreateController(db);

        var updated = Ok(await controller.Update(1, ValidUpdate() with { CountryCode = "NO", OrganizerAreaId = null, GameActivityId = scenario.Id }));
        db.ChangeTracker.Clear();
        var keptCountry = Ok(await controller.Update(1, ValidUpdate() with { CountryCode = null }));

        Assert.Equal("Norge", updated.CountryName);
        Assert.Null(updated.Details!.OrganizerAreaId);
        Assert.Equal("Et scenarie", updated.Details.GameActivityTitle);
        Assert.Equal("NO", keptCountry.CountryCode);
        Assert.Equal(scenario.Id, keptCountry.Details!.GameActivityId);
    }

    [Fact]
    public async Task Create_WithoutBirthDate_StoresItAsUnknown()
    {
        using var db = CreateDbContext();

        var created = Ok(await CreateController(db).Create(ValidCreate() with { BirthDate = null }));

        Assert.Null(created.BirthDate);
    }

    [Fact]
    public async Task Create_RefusesUnknownCategoryAndTooLongText()
    {
        using var db = CreateDbContext();
        var controller = CreateController(db);

        Assert.IsType<BadRequestObjectResult>((await controller.Create(ValidCreate() with { CategoryId = 999 })).Result);
        Assert.IsType<BadRequestObjectResult>((await controller.Create(ValidCreate() with { FirstName = new string('a', 129) })).Result);
        Assert.IsType<BadRequestObjectResult>((await controller.Create(ValidCreate() with { DesiredActivities = 256 })).Result);
        Assert.Empty(db.Participants);
    }

    [Fact]
    public async Task Get_ShowsEverythingToEditors_WithPreviousAndNext()
    {
        using var db = CreateDbContext();
        await AddAsync(db, 2);
        await AddAsync(db, 5, p => { p.AdminNote = "Intern note"; p.CommentNote = "Fra tilmeldingen"; p.OrganizerAreaId = OrganizerAreaIds.BoardGameDesignerId; });
        await AddAsync(db, 9);

        var participant = Ok(await CreateController(db).Get(5));

        Assert.True(participant.CanEdit);
        Assert.Equal(2, participant.PreviousId);
        Assert.Equal(9, participant.NextId);
        Assert.NotNull(participant.Details);
        Assert.Equal("Intern note", participant.Details.AdminNote);
        Assert.Equal("Fra tilmeldingen", participant.Details.CommentNote);
        Assert.Null(participant.Details.SleepingNote);
        Assert.Equal("Brætspilsdesigner", participant.Details.OrganizerAreaName);
        // Sleeping places are not ported yet; the participant page shows that while they are null.
        // The participant has no wear, tickets or meals, so nothing costs anything. Without a confirmed signup the
        // original price is 0, as in the previous system.
        Assert.Empty(participant.Details.WearOrders);
        Assert.Empty(participant.Details.Tickets);
        Assert.Empty(participant.Details.Meals);
        Assert.Null(participant.Details.SleepingPlaces);
        Assert.Equal(new ParticipantPriceDto(0, 0, 0, 0, 0, 0, 0, 0), participant.Price);
        // No photo and no template yet
        Assert.Equal(new ParticipantIdCardDto(null, null, null, null), participant.Details.IdCard);
        // The hero force tasks are not ported yet either; the participant hasn't said when they can help
        Assert.NotNull(participant.Programme);
        Assert.Empty(participant.Programme.HeroTasks!);
        Assert.Empty(participant.Programme.HeroSignups);
    }

    // Wednesday 24 March 2027 at the given UTC hour (Copenhagen is UTC+1 that week until Sunday)
    private static DateTime Wednesday(int hour) => new(2027, 3, 24, hour, 0, 0, DateTimeKind.Utc);

    private static Activity Game(int id, string title, AutoSignupCategory autoSignup = AutoSignupCategory.None) =>
        new() { Id = id, Title = title, AutoSignupCategory = autoSignup };

    private static Schedule ScheduleOf(int id, Activity activity, DateTime start, Room? room = null) =>
        new() { Id = id, ActivityId = activity.Id, StartTime = start, EndTime = start.AddHours(4), RoomId = room?.Id };

    [Fact]
    public async Task Get_ListsTheParticipantsSeatsByStartTime()
    {
        // The previous system Deltagere::getPladser: the participant's seats, ordered by the schedule's start
        using var db = CreateDbContext();
        await AddAsync(db, 1);
        await AddAsync(db, 2);
        var roomA = new Room { Id = 1, Name = "Lokale A1", Location = "Skolen" };
        var roomB = new Room { Id = 2, Name = "Lokale B2", Location = "" };
        var late = Game(1, "Sent spil");
        var early = Game(2, "Tidligt spil");
        db.AddRange(roomA, roomB, late, early);
        db.AddRange(ScheduleOf(10, late, Wednesday(18)), ScheduleOf(20, early, Wednesday(8)));
        db.Runs.AddRange(
            new Run { Id = 100, ScheduleId = 10, Number = 3, RoomId = 2 },
            new Run { Id = 200, ScheduleId = 20, Number = 1, RoomId = 1 });
        db.RunSeats.AddRange(
            new RunSeat { RunId = 100, SeatNumber = 1, ParticipantId = 1, Role = RunSeatRole.GameMaster },
            new RunSeat { RunId = 200, SeatNumber = 1, ParticipantId = 1, Role = RunSeatRole.Player },
            new RunSeat { RunId = 200, SeatNumber = 2, ParticipantId = 2, Role = RunSeatRole.Player });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var activities = Ok(await CreateController(db).Get(1)).Programme!.Activities;

        Assert.Equal(
            new ParticipantActivityDto[]
            {
                new ParticipantActivityDto(2, "Tidligt spil", Wednesday(8), Wednesday(12), ParticipantActivityRole.Player, 200, 1, "Lokale A1", "Skolen"),
                new ParticipantActivityDto(1, "Sent spil", Wednesday(18), Wednesday(22), ParticipantActivityRole.GameMaster, 100, 3, "Lokale B2", ""),
            },
            activities);
    }

    [Fact]
    public async Task Get_ListsNoActivitiesForAParticipantWithoutSeats()
    {
        using var db = CreateDbContext();
        await AddAsync(db, 1);

        Assert.Empty(Ok(await CreateController(db).Get(1)).Programme!.Activities);
    }

    [Fact]
    public async Task Get_ListsTheSignupWishesByTheSchedulesStart()
    {
        // The previous system visdeltager's Aktivitetstilmeldinger box (DeltagereTilmeldinger::getDeltagerTilmeldinger)
        using var db = CreateDbContext();
        await AddAsync(db, 1);
        var late = Game(1, "Sent spil");
        var early = Game(2, "Tidligt spil");
        db.AddRange(late, early, ScheduleOf(10, late, Wednesday(18)), ScheduleOf(20, early, Wednesday(8)));
        db.ScheduleSignups.AddRange(
            new ScheduleSignup { ParticipantId = 1, ScheduleId = 10, Role = RunSeatRole.Player, Priority = 2 },
            new ScheduleSignup { ParticipantId = 1, ScheduleId = 20, Role = RunSeatRole.GameMaster, Priority = 0 });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var signups = Ok(await CreateController(db).Get(1)).Programme!.ActivitySignups;

        Assert.Equal(
            new[]
            {
                new ParticipantActivitySignupDto(2, "Tidligt spil", "", 20, Wednesday(8), Wednesday(12), 0, RunSeatRole.GameMaster),
                new ParticipantActivitySignupDto(1, "Sent spil", "", 10, Wednesday(18), Wednesday(22), 2, RunSeatRole.Player),
            },
            signups);
    }

    [Fact]
    public async Task Get_AddsTheOwnGameAndAutomaticSignupsForBoardGameDesigners()
    {
        // The previous system getPladser adds SpecialSpots for work_area 2: every schedule of the designer's own game as
        // "designer" (getDesignerDuties) and every schedule of the activities with automatic signup for designers as
        // "spiller" (getAutoSpots). They have no run, and the room is the schedule's meeting room.
        using var db = CreateDbContext();
        var room = new Room { Id = 1, Name = "Brætspilscafeen", Location = "Hallen" };
        var ownGame = Game(1, "Mit spil");
        var designerMeeting = Game(2, "Designermøde", AutoSignupCategory.Designer);
        var authorMeeting = Game(3, "Forfattermøde", AutoSignupCategory.Author);
        var seatGame = Game(4, "Andet spil");
        db.AddRange(room, ownGame, designerMeeting, authorMeeting, seatGame);
        db.AddRange(
            ScheduleOf(10, ownGame, Wednesday(14), room),
            ScheduleOf(11, ownGame, Wednesday(9)),
            ScheduleOf(20, designerMeeting, Wednesday(9), room),
            ScheduleOf(30, authorMeeting, Wednesday(9), room),
            ScheduleOf(40, seatGame, Wednesday(9), room));
        db.Runs.Add(new Run { Id = 400, ScheduleId = 40, Number = 2, RoomId = 1 });
        db.RunSeats.Add(new RunSeat { RunId = 400, SeatNumber = 1, ParticipantId = 1, Role = RunSeatRole.Player });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        await AddAsync(db, 1, p => { p.OrganizerAreaId = OrganizerAreaIds.BoardGameDesignerId; p.GameActivityId = 1; });

        var activities = Ok(await CreateController(db).Get(1)).Programme!.Activities;

        // At 9:00 the seat comes first, then the own game, then the automatic signup, as PHP's stable uasort keeps them.
        // The author meeting is not for designers.
        Assert.Equal(
            new ParticipantActivityDto[]
            {
                new ParticipantActivityDto(4, "Andet spil", Wednesday(9), Wednesday(13), ParticipantActivityRole.Player, 400, 2, "Brætspilscafeen", "Hallen"),
                new ParticipantActivityDto(1, "Mit spil", Wednesday(9), Wednesday(13), ParticipantActivityRole.Designer, null, null, null, null),
                new ParticipantActivityDto(2, "Designermøde", Wednesday(9), Wednesday(13), ParticipantActivityRole.Player, null, null, "Brætspilscafeen", "Hallen"),
                new ParticipantActivityDto(1, "Mit spil", Wednesday(14), Wednesday(18), ParticipantActivityRole.Designer, null, null, "Brætspilscafeen", "Hallen"),
            },
            activities);
    }

    [Fact]
    public async Task Get_AddsOnlyTheAutomaticSignupsForADesignerWithoutAGame()
    {
        using var db = CreateDbContext();
        var designerMeeting = Game(2, "Designermøde", AutoSignupCategory.Designer);
        db.Add(designerMeeting);
        db.Add(ScheduleOf(20, designerMeeting, Wednesday(9)));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        await AddAsync(db, 1, p => p.OrganizerAreaId = OrganizerAreaIds.BoardGameDesignerId);

        var activities = Ok(await CreateController(db).Get(1)).Programme!.Activities;

        Assert.Equal(ParticipantActivityRole.Player, Assert.Single(activities).Role);
    }

    [Theory]
    [InlineData(OrganizerAreaIds.ScenarioAuthorId)]
    [InlineData(17)]
    public async Task Get_AddsNoAutomaticSignupsForOtherOrganizerAreas(int organizerAreaId)
    {
        // Legacy: getAutoSpots knows authors (1, 54-56) and designers (2, 17-19), but getPladser only asks for
        // work_area 2, so authors and the other designer areas get no extra rows. Kept on purpose for now; the user
        // wants the other areas added later (see LoadActivitiesAsync).
        using var db = CreateDbContext();
        var ownGame = Game(1, "Mit scenarie");
        var authorMeeting = Game(2, "Forfattermøde", AutoSignupCategory.Author);
        var designerMeeting = Game(3, "Designermøde", AutoSignupCategory.Designer);
        db.AddRange(ownGame, authorMeeting, designerMeeting);
        db.AddRange(ScheduleOf(10, ownGame, Wednesday(9)), ScheduleOf(20, authorMeeting, Wednesday(9)), ScheduleOf(30, designerMeeting, Wednesday(9)));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        await AddAsync(db, 1, p => { p.OrganizerAreaId = organizerAreaId; p.GameActivityId = 1; });

        Assert.Empty(Ok(await CreateController(db).Get(1)).Programme!.Activities);
    }

    [Fact]
    public async Task Get_MarksParticipantsUnder18OnTheConventionsFirstDay()
    {
        // The previous system: Deltagere::getAge(con.start) < 18. Everyone who can open the page sees it.
        using var db = CreateDbContext();
        await AddAsync(db, 1, p => p.BirthDate = new DateOnly(2009, 3, 25));
        await AddAsync(db, 2, p => p.BirthDate = new DateOnly(2009, 3, 24));
        await AddAsync(db, 3, p => p.BirthDate = null);
        var start = new DateOnly(2027, 3, 24);
        var viewer = CreateController(db, canEdit: false, conventionStart: start);

        Assert.True(Ok(await viewer.Get(1)).IsUnder18);
        // 18 on the first day
        Assert.False(Ok(await viewer.Get(2)).IsUnder18);
        // An unknown birth date has no age
        Assert.False(Ok(await viewer.Get(3)).IsUnder18);
    }

    [Fact]
    public async Task Get_MarksALateSignupFromTheLatestSignup()
    {
        // Agreed 2026-11-18: the latest signup (Tilmeldt) decides, not the creation time, and the end date is on time
        using var db = CreateDbContext();
        var created = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        await AddAsync(db, 1, p => { p.CreatedAt = created; p.SignedUpAt = new DateTime(2027, 2, 10, 10, 0, 0, DateTimeKind.Utc); });
        await AddAsync(db, 2, p => { p.CreatedAt = created; p.SignedUpAt = new DateTime(2027, 2, 1, 20, 0, 0, DateTimeKind.Utc); });
        var controller = CreateController(db, signupEnd: new DateOnly(2027, 2, 1));

        Assert.True(Ok(await controller.Get(1)).Details!.IsLateSignup);
        Assert.False(Ok(await controller.Get(2)).Details!.IsLateSignup);
        Assert.False(Ok(await CreateController(db, signupEnd: null).Get(1)).Details!.IsLateSignup);

        var savedDates = await db.SignupSettings.SingleAsync(TestContext.Current.CancellationToken);
        savedDates.DatesRevision = 1;
        savedDates.SignupEnd = new DateOnly(2027, 2, 10);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        Assert.False(Ok(await controller.Get(1)).Details!.IsLateSignup);
    }

    [Fact]
    public async Task Get_MarksNobodyUnder18WhileTheConventionStartIsNotSet()
    {
        using var db = CreateDbContext();
        await AddAsync(db, 1, p => p.BirthDate = new DateOnly(2015, 1, 1));

        Assert.False(Ok(await CreateController(db, conventionStart: null).Get(1)).IsUnder18);
    }

    [Fact]
    public async Task Get_HidesEverythingBelowThePersonalInfoFromViewers()
    {
        // The previous system visdeltager hides the rest of the page, notes included, from the Read-only roles. Only the Pris
        // breakdown box (Price) is left for them.
        using var db = CreateDbContext();
        await AddAsync(db, 1, p => { p.AdminNote = "Intern note"; p.Email = "x@example.invalid"; });

        var participant = Ok(await CreateController(db, canEdit: false).Get(1));

        Assert.False(participant.CanEdit);
        Assert.Null(participant.Details);
        Assert.Null(participant.Programme);
        Assert.NotNull(participant.Price);
        Assert.Equal("x@example.invalid", participant.Email);
    }

    [Fact]
    public async Task Get_ShowsTheActivitiesToViewersWhoMayViewActivities()
    {
        // The previous system's "Read-only activity" role sees the boxes below the notes (Aktiviteter, Aktivitetstilmeldinger and the
        // hero force boxes) but nothing else of the Read-only part. Agreed 2026-11-18: in Fastasys, a user who may view
        // participants and activities.
        using var db = CreateDbContext();
        await AddAsync(db, 1, p => p.AdminNote = "Intern note");
        var game = Game(1, "Spil");
        db.AddRange(game, ScheduleOf(10, game, Wednesday(8)));
        db.ScheduleSignups.Add(new ScheduleSignup { ParticipantId = 1, ScheduleId = 10, Role = RunSeatRole.Player, Priority = 1 });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var participant = Ok(await CreateController(db, canEdit: false, mayViewActivities: true).Get(1));

        Assert.False(participant.CanEdit);
        Assert.Null(participant.Details);
        Assert.NotNull(participant.Programme);
        Assert.Empty(participant.Programme.Activities);
        Assert.Equal(10, Assert.Single(participant.Programme.ActivitySignups).ScheduleId);
        Assert.Empty(participant.Programme.HeroTasks!);
        Assert.Empty(participant.Programme.HeroSignups);
    }

    [Fact]
    public async Task Get_FindsAParticipantFromTheirBadge()
    {
        using var db = CreateDbContext();
        await AddAsync(db, 42);
        var year = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, "Europe/Copenhagen").Year;
        var badge = long.Parse(ParticipantBadge.Ean8ForParticipant(42, year));

        var participant = Ok(await CreateController(db).Get(badge));

        Assert.Equal(42, participant.Id);
    }

    [Fact]
    public async Task Get_UnknownParticipant_IsNotFound()
    {
        using var db = CreateDbContext();

        Assert.IsType<NotFoundObjectResult>((await CreateController(db).Get(77)).Result);
    }

    [Fact]
    public async Task Update_KeepsBothAddressLines()
    {
        // The previous system joined the lines with a space in the form and split them on a comma, losing line 2 (fixed)
        using var db = CreateDbContext();
        await AddAsync(db, 1);

        await CreateController(db).Update(1, ValidUpdate() with { AddressLine1 = "Testvej 1", AddressLine2 = "2. th" });

        var stored = await db.Participants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal("Testvej 1", stored.AddressLine1);
        Assert.Equal("2. th", stored.AddressLine2);
    }

    [Fact]
    public async Task Update_ChangesTheLanguagesOnlyWhenOneIsTicked()
    {
        using var db = CreateDbContext();
        await AddAsync(db, 1, p => p.ActivityLanguages = [ParticipantLanguage.English]);
        var controller = CreateController(db);

        await controller.Update(1, ValidUpdate() with { ActivityLanguages = [] });
        var unchanged = await db.Participants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();

        await controller.Update(1, ValidUpdate() with { ActivityLanguages = [ParticipantLanguage.Scandinavian, ParticipantLanguage.Danish] });
        var changed = await db.Participants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);

        Assert.Equal([ParticipantLanguage.English], unchanged.ActivityLanguages);
        Assert.Equal([ParticipantLanguage.Danish, ParticipantLanguage.Scandinavian], changed.ActivityLanguages);
    }

    [Fact]
    public async Task Update_CanAnnulAndStampsUpdated()
    {
        using var db = CreateDbContext();
        await AddAsync(db, 1, p => p.UpdatedAt = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        var updated = Ok(await CreateController(db).Update(1, ValidUpdate() with { IsAnnulled = true }));

        var stored = await db.Participants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
        Assert.True(updated.Details!.IsAnnulled);
        Assert.True(stored.UpdatedAt > new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public async Task UpdateField_ChangesFirstAndLastNameSeparately()
    {
        // The previous system edited "Navn" as one text and split it at the last space (fixed)
        using var db = CreateDbContext();
        await AddAsync(db, 1);
        var logger = new RecordingLogger<ParticipantsController>();
        var controller = CreateController(db, logger: logger);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "42")])),
            },
        };

        await controller.UpdateField(1, "firstName", new UpdateParticipantFieldDto(Json("Anna")));
        db.ChangeTracker.Clear();
        await controller.UpdateField(1, "lastName", new UpdateParticipantFieldDto(Json("van der Berg")));

        var stored = await db.Participants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal("Anna", stored.FirstName);
        Assert.Equal("van der Berg", stored.LastName);
        var rejected = await controller.UpdateField(1, "firstName\r\nsynthetic-forged", new UpdateParticipantFieldDto(Json("Ignored")));
        Assert.IsType<BadRequestObjectResult>(rejected.Result);
        Assert.Equal(
            ["Participant 1 field updated by user 42", "Participant 1 field updated by user 42"],
            logger.Messages
        );
        Assert.DoesNotContain("firstName", logger.StructuredValues);
        Assert.DoesNotContain("lastName", logger.StructuredValues);
        Assert.Equal("Anna", (await db.Participants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).FirstName);
    }

    [Fact]
    public async Task UpdateField_AcceptsANicknameOf256Characters()
    {
        using var db = CreateDbContext();
        await AddAsync(db, 1);
        var controller = CreateController(db);

        var accepted = Ok(await controller.UpdateField(1, "nickname", new UpdateParticipantFieldDto(Json(new string('x', 256)))));
        db.ChangeTracker.Clear();
        var refused = await controller.UpdateField(1, "nickname", new UpdateParticipantFieldDto(Json(new string('y', 257))));

        var stored = await db.Participants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(256, accepted.Nickname.Length);
        Assert.IsType<BadRequestObjectResult>(refused.Result);
        Assert.Equal(new string('x', 256), stored.Nickname);
    }

    [Fact]
    public async Task UpdateField_RefusesAnInvalidBirthDate_AndNullMeansUnknown()
    {
        // The previous system stored 0000-00-00 when it couldn't read the date (fixed)
        using var db = CreateDbContext();
        await AddAsync(db, 1, p => p.BirthDate = new DateOnly(1990, 1, 1));
        var controller = CreateController(db);

        var refused = await controller.UpdateField(1, "birthDate", new UpdateParticipantFieldDto(Json("31-02-1990")));
        db.ChangeTracker.Clear();
        var kept = await db.Participants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
        var changed = Ok(await controller.UpdateField(1, "birthDate", new UpdateParticipantFieldDto(Json("1991-12-24"))));
        db.ChangeTracker.Clear();
        var cleared = Ok(await controller.UpdateField(1, "birthDate", new UpdateParticipantFieldDto(Json(null))));

        Assert.IsType<BadRequestObjectResult>(refused.Result);
        Assert.Equal(new DateOnly(1990, 1, 1), kept.BirthDate);
        Assert.Equal(new DateOnly(1991, 12, 24), changed.BirthDate);
        Assert.Null(cleared.BirthDate);
    }

    [Theory]
    [InlineData("password")]
    [InlineData("id")]
    [InlineData("createdAt")]
    [InlineData("activityLanguages")]
    public async Task UpdateField_RefusesFieldsThePageDoesNotOffer(string field)
    {
        // The previous system set any column the browser named; only the participant page's fields can be changed now
        using var db = CreateDbContext();
        await AddAsync(db, 1);

        var result = await CreateController(db).UpdateField(1, field, new UpdateParticipantFieldDto(Json("x")));

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task UpdateField_NormalizesThePhoneNumber()
    {
        using var db = CreateDbContext();
        await AddAsync(db, 1);

        var updated = Ok(await CreateController(db).UpdateField(1, "phoneNumber", new UpdateParticipantFieldDto(Json(" 004587654321"))));

        Assert.Equal("87654321", updated.PhoneNumber);
    }

    [Fact]
    public async Task UpdateField_ChecksPronounsAndSelects()
    {
        using var db = CreateDbContext();
        await AddAsync(db, 1);
        var scenario = new Activity { Title = "Et scenarie", Type = ActivityType.Scenario };
        var quest = new Activity { Title = "En quest", Type = ActivityType.Quest };
        db.Activities.AddRange(scenario, quest);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var controller = CreateController(db);

        async Task<bool> Accepted(string field, object? value)
        {
            db.ChangeTracker.Clear();
            return (await controller.UpdateField(1, field, new UpdateParticipantFieldDto(Json(value)))).Result is OkObjectResult;
        }

        Assert.True(await Accepted("pronouns", "fsfo"));
        Assert.False(await Accepted("pronouns", "fsfs"));
        // The previous system could set "Ingen"; nobody can be given no pronouns since 2026-11-21
        Assert.False(await Accepted("pronouns", "none"));
        Assert.True(await Accepted("categoryId", ParticipantCategory.OrganizerId));
        Assert.False(await Accepted("categoryId", 99));
        Assert.True(await Accepted("countryCode", "SE"));
        Assert.False(await Accepted("countryCode", "XX"));
        Assert.True(await Accepted("organizerAreaId", OrganizerAreaIds.ScenarioAuthorId));
        Assert.True(await Accepted("organizerAreaId", null));
        Assert.False(await Accepted("organizerAreaId", 9999));
        // The page only offers scenarios and board games
        Assert.True(await Accepted("gameActivityId", scenario.Id));
        Assert.False(await Accepted("gameActivityId", quest.Id));
        Assert.True(await Accepted("gameActivityId", null));
        Assert.True(await Accepted("preferredLanguage", "English"));
        Assert.False(await Accepted("preferredLanguage", "1"));
        Assert.False(await Accepted("isNoShow", "ja"));
        Assert.False(await Accepted("isNoShow", true));
        Assert.False(await Accepted("smsSignup", true));
        Assert.False(await Accepted("extraVouchers", 128));
        Assert.True(await Accepted("maxGameMasterRuns", null));
    }

    [Fact]
    public async Task UpdateField_SetsASignupNote()
    {
        using var db = CreateDbContext();
        await AddAsync(db, 1);

        var updated = Ok(await CreateController(db).UpdateField(1, "sleepingNote", new UpdateParticipantFieldDto(Json("Sover let"))));

        Assert.Equal("Sover let", updated.Details!.SleepingNote);
    }

    [Fact]
    public async Task Delete_RefusesAParticipantWhoIsNotAnnulled()
    {
        using var db = CreateDbContext();
        await AddAsync(db, 1);

        var result = await CreateController(db).Delete(1);

        Assert.IsType<ConflictObjectResult>(result);
        Assert.Single(db.Participants);
    }

    [Fact]
    public async Task Delete_RemovesTheParticipantsSignupWishes()
    {
        // The previous system removes deltagere_tilmeldinger with the participant
        using var db = CreateDbContext();
        await AddAsync(db, 1, p => p.IsAnnulled = true);
        await AddAsync(db, 2);
        var activity = Game(1, "Spil");
        db.AddRange(activity, ScheduleOf(10, activity, Wednesday(8)));
        db.ScheduleSignups.AddRange(
            new ScheduleSignup { ParticipantId = 1, ScheduleId = 10, Role = RunSeatRole.Player, Priority = 1 },
            new ScheduleSignup { ParticipantId = 2, ScheduleId = 10, Role = RunSeatRole.Player, Priority = 1 });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();

        await CreateController(db).Delete(1);

        Assert.Equal([2], db.ScheduleSignups.Select(s => s.ParticipantId));
    }

    [Fact]
    public async Task Delete_RemovesTheParticipantsPhoto()
    {
        // The previous system's participantphotoidentifiers cascades with the participant
        using var db = CreateDbContext();
        await AddAsync(db, 1, p => p.IsAnnulled = true);
        await AddAsync(db, 2);
        db.ParticipantPhotos.AddRange(
            new ParticipantPhoto { ParticipantId = 1, Original = [1], OriginalContentType = "image/png", Cropped = [1], CroppedContentType = "image/png" },
            new ParticipantPhoto { ParticipantId = 2, Original = [1], OriginalContentType = "image/png", Cropped = [1], CroppedContentType = "image/png" });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();

        await CreateController(db).Delete(1);

        Assert.Equal([2], db.ParticipantPhotos.Select(p => p.ParticipantId));
    }

    [Fact]
    public async Task Get_FillsTheIdCardBoxWithThePhotoAndTheTemplates()
    {
        // The previous system visdeltager's IDkort box: the cropped photo, the participant's template and the category's
        using var db = CreateDbContext();
        var category = new IdCardTemplate { Name = "Arrangør27" };
        var own = new IdCardTemplate { Name = "Infonaut27" };
        db.IdCardTemplates.AddRange(category, own);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        (await db.ParticipantCategories.SingleAsync(c => c.Id == ParticipantCategory.OrganizerId, TestContext.Current.CancellationToken)).IdCardTemplateId = category.Id;
        var uploaded = new DateTime(2027, 2, 1, 12, 0, 0, DateTimeKind.Utc);
        db.ParticipantPhotos.Add(new ParticipantPhoto { ParticipantId = 1, Original = [1], OriginalContentType = "image/png", Cropped = [1], CroppedContentType = "image/png", UpdatedAt = uploaded });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();
        await AddAsync(db, 1, p => p.CategoryId = ParticipantCategory.OrganizerId);
        await AddAsync(db, 2, p => { p.CategoryId = ParticipantCategory.OrganizerId; p.IdCardTemplateId = own.Id; });

        var withPhoto = Ok(await CreateController(db).Get(1)).Details!.IdCard;
        var withOwn = Ok(await CreateController(db).Get(2)).Details!.IdCard;

        Assert.Equal(new ParticipantIdCardDto($"/api/participants/1/photo/cropped?v={uploaded.Ticks}", null, null, "Arrangør27"), withPhoto);
        Assert.Equal(new ParticipantIdCardDto(null, own.Id, "Infonaut27", "Arrangør27"), withOwn);
    }

    [Fact]
    public async Task UpdateField_SetsAndClearsTheParticipantsIdCardTemplate()
    {
        // The previous system "participant-template": 0 ("Default") removes the participant's own template
        using var db = CreateDbContext();
        var template = new IdCardTemplate { Name = "Infonaut27" };
        db.IdCardTemplates.Add(template);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        await AddAsync(db, 1);
        var controller = CreateController(db);

        Assert.Equal(template.Id, Ok(await controller.UpdateField(1, "idCardTemplateId", new UpdateParticipantFieldDto(Json(template.Id)))).Details!.IdCard.TemplateId);
        Assert.Null(Ok(await controller.UpdateField(1, "idCardTemplateId", new UpdateParticipantFieldDto(Json(0)))).Details!.IdCard.TemplateId);
        Ok(await controller.UpdateField(1, "idCardTemplateId", new UpdateParticipantFieldDto(Json(template.Id))));
        Assert.Null(Ok(await controller.UpdateField(1, "idCardTemplateId", new UpdateParticipantFieldDto(Json(null)))).Details!.IdCard.TemplateId);
        Assert.IsType<BadRequestObjectResult>((await controller.UpdateField(1, "idCardTemplateId", new UpdateParticipantFieldDto(Json(999)))).Result);
    }

    [Fact]
    public async Task GetOptions_ListsTheIdCardTemplates()
    {
        using var db = CreateDbContext();
        db.IdCardTemplates.AddRange(new IdCardTemplate { Name = "B" }, new IdCardTemplate { Name = "A" });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var options = Ok(await CreateController(db).GetOptions());

        Assert.Equal(["B", "A"], options.IdCardTemplates.Select(t => t.Name));
    }

    private static TicketType Ticket(int id, string name, TicketKind kind, int day = 24, bool partout = false, int price = 100) =>
        new() { Id = id, Name = name, Price = price, Day = new DateOnly(2027, 3, day), Kind = kind, IsAllConvention = partout };

    [Fact]
    public async Task Get_PricesWhatTheParticipantHas()
    {
        // The previous system visdeltager's Pris breakdown box (Deltagere::calc*, see PriceRulesTests for the rules). The
        // participant is a Brætspilsdesigner with Økonomisk støtte, whose confirmed signup cost 1200.
        using var db = CreateDbContext();
        await AddAsync(db, 1, p => { p.OrganizerAreaId = OrganizerAreaIds.BoardGameDesignerId; p.FinancialSupport = true; p.OriginalPrice = 1200; });
        await AddAsync(db, 2);

        db.TicketTypes.AddRange(
            Ticket(1, "Indgang - Partout", TicketKind.Entrance, partout: true, price: 400),
            Ticket(3, "Overnatning - Enkelt", TicketKind.Sleeping, price: 150),
            Ticket(5, "Alea medlemskab", TicketKind.AleaMembership, price: 50),
            Ticket(7, "Ottofest", TicketKind.Other, price: 75));
        db.ParticipantTickets.AddRange(
            new ParticipantTicket { ParticipantId = 1, TicketTypeId = 1 },
            new ParticipantTicket { ParticipantId = 1, TicketTypeId = 3 },
            new ParticipantTicket { ParticipantId = 1, TicketTypeId = 5 },
            new ParticipantTicket { ParticipantId = 1, TicketTypeId = 7 },
            new ParticipantTicket { ParticipantId = 2, TicketTypeId = 1 });

        db.FoodTypes.AddRange(
            new FoodType { Id = 1, Name = "Morgenmad", MealPeriod = MealPeriod.Breakfast, Price = 45.50m },
            new FoodType { Id = 2, Name = "Aftensmad", MealPeriod = MealPeriod.Dinner, Price = 60m },
            new FoodType { Id = 3, Name = "Frokost", MealPeriod = MealPeriod.Lunch, Price = 30m });
        db.ParticipantFoods.AddRange(
            // 3 breakfasts, of which 2 are free; the free dinner; a lunch, which is never free
            new ParticipantFood { ParticipantId = 1, FoodTypeId = 1, Date = Wednesday(0), Quantity = 1 },
            new ParticipantFood { ParticipantId = 1, FoodTypeId = 1, Date = Wednesday(0).AddDays(1), Quantity = 2 },
            new ParticipantFood { ParticipantId = 1, FoodTypeId = 2, Date = Wednesday(0), Quantity = 1 },
            new ParticipantFood { ParticipantId = 1, FoodTypeId = 3, Date = Wednesday(0), Quantity = 1 },
            // Sold on the Madbørs: no portions left
            new ParticipantFood { ParticipantId = 1, FoodTypeId = 3, Date = Wednesday(0).AddDays(1), Quantity = 0 },
            new ParticipantFood { ParticipantId = 2, FoodTypeId = 2, Date = Wednesday(0), Quantity = 1 });

        var shirt = new WearType { Id = 1, NameDanish = "T-shirt" };
        shirt.Prices.Add(new WearPrice { Id = 1, ParticipantCategoryId = ParticipantCategory.ParticipantId, Price = 100 });
        db.WearTypes.Add(shirt);
        db.ParticipantWearOrders.AddRange(
            new ParticipantWearOrder { ParticipantId = 1, WearPriceId = 1, Amount = 2 },
            new ParticipantWearOrder { ParticipantId = 2, WearPriceId = 1, Amount = 5 });

        var room = new Room { Id = 1, Name = "Lokale A1", Location = "Skolen" };
        var paid = Game(1, "Betalt spil");
        paid.Price = 30;
        var free = Game(2, "Gratis spil");
        var designerMeeting = Game(3, "Designermøde", AutoSignupCategory.Designer);
        designerMeeting.Price = 20;
        db.AddRange(room, paid, free, designerMeeting);
        db.AddRange(
            ScheduleOf(10, paid, Wednesday(9)),
            ScheduleOf(11, paid, Wednesday(14)),
            ScheduleOf(20, free, Wednesday(9)),
            ScheduleOf(30, designerMeeting, Wednesday(18), room));
        // Wishes: to play both runs of the paid game, to run it, and to play the free one
        db.ScheduleSignups.AddRange(
            new ScheduleSignup { ParticipantId = 1, ScheduleId = 10, Role = RunSeatRole.Player, Priority = 1 },
            new ScheduleSignup { ParticipantId = 1, ScheduleId = 11, Role = RunSeatRole.Player, Priority = 2 },
            new ScheduleSignup { ParticipantId = 1, ScheduleId = 11, Role = RunSeatRole.GameMaster, Priority = 1 },
            new ScheduleSignup { ParticipantId = 1, ScheduleId = 20, Role = RunSeatRole.Player, Priority = 1 },
            new ScheduleSignup { ParticipantId = 2, ScheduleId = 10, Role = RunSeatRole.Player, Priority = 1 });
        // Seats: playing the paid game once and running it once; the designer meeting is an automatic spot
        db.Runs.AddRange(
            new Run { Id = 100, ScheduleId = 10, Number = 1, RoomId = 1 },
            new Run { Id = 110, ScheduleId = 11, Number = 1, RoomId = 1 });
        db.RunSeats.AddRange(
            new RunSeat { RunId = 100, SeatNumber = 1, ParticipantId = 1, Role = RunSeatRole.Player },
            new RunSeat { RunId = 110, SeatNumber = 1, ParticipantId = 1, Role = RunSeatRole.GameMaster },
            new RunSeat { RunId = 100, SeatNumber = 2, ParticipantId = 2, Role = RunSeatRole.Player });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();

        var price = Ok(await CreateController(db).Get(1)).Price;

        Assert.Equal(
            new ParticipantPriceDto(
                OriginalPrice: 1200,
                Entry: 400 + 150,
                Food: 45.50m + 30m,
                Wear: 2 * 100,
                SignedUpActivities: 30 + 30,
                AssignedActivities: 30 + 20,
                Other: 75,
                Alea: 50),
            price);
        Assert.Equal(1010.50m, price.SignupTotal);
        Assert.Equal(1000.50m, price.CheckInTotal);
    }

    [Fact]
    public async Task Get_ShowsAnOriginalPriceOf0_WithoutAConfirmedSignup()
    {
        // The previous system's original_price defaults to 0 and the box shows it (the user, 2026-12-07)
        using var db = CreateDbContext();
        await AddAsync(db, 1);

        var price = Ok(await CreateController(db).Get(1)).Price;

        Assert.Equal(0, price.OriginalPrice);
    }

    [Fact]
    public async Task Get_LeavesCancelledSchedulesOutOfThePrice()
    {
        // The previous system has no cancellation. The user decided (2026-12-05) that wishes and spots on a cancelled schedule
        // cost nothing; the automatic spots of a Brætspilsdesigner included.
        using var db = CreateDbContext();
        await AddAsync(db, 1, p => p.OrganizerAreaId = OrganizerAreaIds.BoardGameDesignerId);
        var room = new Room { Id = 1, Name = "Lokale A1", Location = "Skolen" };
        var paid = Game(1, "Betalt spil");
        paid.Price = 30;
        var designerMeeting = Game(3, "Designermøde", AutoSignupCategory.Designer);
        designerMeeting.Price = 20;
        db.AddRange(room, paid, designerMeeting);
        var cancelled = ScheduleOf(11, paid, Wednesday(14));
        cancelled.CancelledAt = new DateTimeOffset(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);
        var cancelledMeeting = ScheduleOf(30, designerMeeting, Wednesday(18), room);
        cancelledMeeting.CancelledAt = cancelled.CancelledAt;
        db.AddRange(ScheduleOf(10, paid, Wednesday(9)), cancelled, ScheduleOf(31, designerMeeting, Wednesday(8), room), cancelledMeeting);
        db.ScheduleSignups.AddRange(
            new ScheduleSignup { ParticipantId = 1, ScheduleId = 10, Role = RunSeatRole.Player, Priority = 1 },
            new ScheduleSignup { ParticipantId = 1, ScheduleId = 11, Role = RunSeatRole.Player, Priority = 2 });
        db.Runs.AddRange(
            new Run { Id = 100, ScheduleId = 10, Number = 1, RoomId = 1 },
            new Run { Id = 110, ScheduleId = 11, Number = 1, RoomId = 1 });
        db.RunSeats.AddRange(
            new RunSeat { RunId = 100, SeatNumber = 1, ParticipantId = 1, Role = RunSeatRole.Player },
            new RunSeat { RunId = 110, SeatNumber = 1, ParticipantId = 1, Role = RunSeatRole.Player });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();

        var participant = Ok(await CreateController(db).Get(1));

        Assert.Equal(30m, participant.Price.SignedUpActivities);
        // The seat on schedule 10 and the automatic spot on the meeting that is not cancelled
        Assert.Equal(30m + 20m, participant.Price.AssignedActivities);
        // The Aktiviteter box still lists every spot
        Assert.Equal(4, participant.Programme!.Activities.Count);
    }

    [Fact]
    public async Task Get_ShowsThePriceToEveryoneWhoCanOpenThePage()
    {
        // The previous system shows the Pris box to its Read-only roles too
        using var db = CreateDbContext();
        db.TicketTypes.Add(Ticket(1, "Indgang - Partout", TicketKind.Entrance, partout: true, price: 400));
        db.ParticipantTickets.Add(new ParticipantTicket { ParticipantId = 1, TicketTypeId = 1 });
        await AddAsync(db, 1);

        var participant = Ok(await CreateController(db, canEdit: false).Get(1));

        Assert.Null(participant.Details);
        Assert.Equal(400m, participant.Price.Entry);
    }

    [Fact]
    public async Task Get_FillsTheIndgangLinesFromTheTicketKinds_InTicketTypeIdOrder()
    {
        // The previous system visdeltager's Indgang/Mad box: deltagere_indgang in indgang id order. The kind decides the line
        // (agreed 2026-11-24): entrance and sleeping have their own lines; Alea membership and the rest are "Andet".
        using var db = CreateDbContext();
        await AddAsync(db, 1);
        await AddAsync(db, 2);
        db.TicketTypes.AddRange(
            Ticket(7, "Ottofest", TicketKind.Other),
            Ticket(3, "Overnatning - Enkelt", TicketKind.Sleeping, day: 25),
            Ticket(5, "Alea medlemskab", TicketKind.AleaMembership),
            Ticket(1, "Indgang - Partout", TicketKind.Entrance, partout: true),
            Ticket(9, "Indgang - Enkelt", TicketKind.Entrance, day: 26));
        db.ParticipantTickets.AddRange(
            new ParticipantTicket { ParticipantId = 1, TicketTypeId = 7 },
            new ParticipantTicket { ParticipantId = 1, TicketTypeId = 3 },
            new ParticipantTicket { ParticipantId = 1, TicketTypeId = 5 },
            new ParticipantTicket { ParticipantId = 1, TicketTypeId = 1 },
            new ParticipantTicket { ParticipantId = 2, TicketTypeId = 9 });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();

        var participant = Ok(await CreateController(db).Get(1));

        Assert.Equal(
            [
                new ParticipantTicketDto(TicketLine.Entrance, true, new DateOnly(2027, 3, 24), "Indgang - Partout"),
                new ParticipantTicketDto(TicketLine.Sleeping, false, new DateOnly(2027, 3, 25), "Overnatning - Enkelt"),
                new ParticipantTicketDto(TicketLine.Other, false, new DateOnly(2027, 3, 24), "Alea medlemskab"),
                // The name is shown as it is; the previous system showed "Fest" for "Ottofest"
                new ParticipantTicketDto(TicketLine.Other, false, new DateOnly(2027, 3, 24), "Ottofest"),
            ],
            participant.Details!.Tickets);
    }

    [Theory]
    [InlineData(TicketKind.Junior, TicketLine.Entrance)]
    [InlineData(TicketKind.JuniorReserve, TicketLine.Entrance)]
    [InlineData(TicketKind.Parent, TicketLine.Entrance)]
    [InlineData(TicketKind.Mattress, TicketLine.Other)]
    [InlineData(TicketKind.TicketFee, TicketLine.Other)]
    [InlineData(TicketKind.Bus, TicketLine.Other)]
    [InlineData(TicketKind.Party, TicketLine.Other)]
    [InlineData(TicketKind.RichUncle, TicketLine.Other)]
    [InlineData(TicketKind.SecretUncle, TicketLine.Other)]
    [InlineData(TicketKind.BankFee, TicketLine.Other)]
    public void TicketLineOf_MapsSignupKindsToTicketLines(TicketKind kind, TicketLine line)
    {
        // The previous system's "Indgang" line held every ticket with "Indgang" in the name, including the junior and parent
        // entrances (agreed 2026-12-06); the rest were "Andet"
        Assert.Equal(line, ParticipantsController.TicketLineOf(kind));
    }

    [Fact]
    public async Task Delete_RemovesTheParticipantsTickets()
    {
        // The previous system Deltagere::delete calls removeEntrance
        using var db = CreateDbContext();
        await AddAsync(db, 1, p => p.IsAnnulled = true);
        await AddAsync(db, 2);
        db.TicketTypes.Add(Ticket(4, "Indgang - Partout", TicketKind.Entrance, partout: true));
        db.ParticipantTickets.AddRange(
            new ParticipantTicket { ParticipantId = 1, TicketTypeId = 4 },
            new ParticipantTicket { ParticipantId = 2, TicketTypeId = 4 });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();

        Assert.IsType<OkObjectResult>(await CreateController(db).Delete(1));

        Assert.Equal([2], db.ParticipantTickets.Select(t => t.ParticipantId));
        Assert.Single(db.TicketTypes);
    }

    [Fact]
    public async Task GetOptions_ListsTheTicketTypesInIdOrder()
    {
        // The search box's Indgang section (the previous system ParticipantModel::getAllIndgang)
        using var db = CreateDbContext();
        db.TicketTypes.AddRange(
            Ticket(2, "Overnatning - Enkelt", TicketKind.Sleeping, day: 25),
            Ticket(1, "Indgang - Partout", TicketKind.Entrance, partout: true));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var options = Ok(await CreateController(db).GetOptions());

        Assert.Equal(
            [
                new TicketTypeOptionDto(1, "Indgang - Partout", new DateOnly(2027, 3, 24), TicketKind.Entrance, true),
                new TicketTypeOptionDto(2, "Overnatning - Enkelt", new DateOnly(2027, 3, 25), TicketKind.Sleeping, false),
            ],
            options.TicketTypes);
    }

    [Fact]
    public async Task Search_FindsParticipantsByTheirTickets()
    {
        // The previous system search box, Indgang section: "ja" has the ticket, "nej" hasn't
        using var db = CreateDbContext();
        await AddAsync(db, 1);
        await AddAsync(db, 2);
        await AddAsync(db, 3);
        db.TicketTypes.AddRange(Ticket(1, "Indgang - Partout", TicketKind.Entrance, partout: true), Ticket(2, "Ottofest", TicketKind.Other));
        db.ParticipantTickets.AddRange(
            new ParticipantTicket { ParticipantId = 1, TicketTypeId = 1 },
            new ParticipantTicket { ParticipantId = 1, TicketTypeId = 2 },
            new ParticipantTicket { ParticipantId = 2, TicketTypeId = 1 });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();
        async Task<IEnumerable<int>> Find(SearchLogic logic, params TicketChoice[] choices) =>
            Ok(await CreateController(db).Search(Search(new ParticipantSearchStepDto(null, new ParticipantCriteria { Tickets = choices }, logic))))
                .Rows.Select(r => r.Id);

        Assert.Equal([1, 2], await Find(SearchLogic.And, new TicketChoice(1, true)));
        Assert.Equal([2], await Find(SearchLogic.And, new TicketChoice(1, true), new TicketChoice(2, false)));
        Assert.Equal([3], await Find(SearchLogic.And, new TicketChoice(1, false), new TicketChoice(2, false)));
        // With "Or" each row is an alternative
        Assert.Equal([1, 3], await Find(SearchLogic.Or, new TicketChoice(2, true), new TicketChoice(1, false)));
        // A type that doesn't exist (any more) is had by nobody
        Assert.Empty(await Find(SearchLogic.And, new TicketChoice(99, true)));
        Assert.Equal([1, 2, 3], await Find(SearchLogic.And, new TicketChoice(99, false)));
    }

    [Fact]
    public async Task AdvancedSearchFindsJuniorReserveButNotAcceptedJunior()
    {
        using var db = CreateDbContext();
        await AddAsync(db, 1);
        await AddAsync(db, 2);
        await AddAsync(db, 3);
        db.TicketTypes.AddRange(Ticket(45, "Indgang Junior", TicketKind.Junior), Ticket(46, "Indgang Junior Reserve", TicketKind.JuniorReserve));
        db.ParticipantTickets.AddRange(new ParticipantTicket { ParticipantId = 1, TicketTypeId = 45 },
            new ParticipantTicket { ParticipantId = 2, TicketTypeId = 46 });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();
        var result = Ok(await CreateController(db).Search(Search(new ParticipantSearchStepDto(null,
            new ParticipantCriteria { Tickets = [new TicketChoice(46, true)] }, SearchLogic.And))));
        Assert.Equal([2], result.Rows.Select(r => r.Id));
    }

    // A T-shirt (wear type 1) with a Deltager price 100 (price 1) and the attribute 100 "Sort" (color); the seeded size
    // 13 is "M"
    private static async Task AddWearAsync(FastasysDbContext db)
    {
        var shirt = new WearType { Id = 1, NameDanish = "T-shirt" };
        shirt.Prices.Add(new WearPrice { Id = 1, ParticipantCategoryId = ParticipantCategory.ParticipantId, Price = 100 });
        db.WearTypes.Add(shirt);
        db.WearAttributes.Add(new WearAttribute { Id = 100, Kind = WearAttributeKind.Color, NameDanish = "Sort", Position = 1 });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Get_FillsTheWearBoxInOrderIdOrder()
    {
        // The previous system visdeltager's Wear box: deltagere_wear_order without ORDER BY, the name with the non-size attributes
        // (getWearName('da', false)), the size, the order's own price and "Udleveret"
        using var db = CreateDbContext();
        await AddAsync(db, 1);
        await AddWearAsync(db);
        var withAttributes = new ParticipantWearOrder { Id = 2, ParticipantId = 1, WearPriceId = 1, Amount = 2, IsReceived = true };
        withAttributes.Attributes.Add(new ParticipantWearOrderAttribute { AttributeId = 100 });
        withAttributes.Attributes.Add(new ParticipantWearOrderAttribute { AttributeId = 13 });
        db.ParticipantWearOrders.AddRange(
            withAttributes,
            new ParticipantWearOrder { Id = 1, ParticipantId = 1, WearPriceId = 1, Amount = 1 });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();

        var participant = Ok(await CreateController(db).Get(1));

        Assert.Equal(
            [
                new ParticipantWearOrderDto(1, "T-shirt", null, 100, false),
                new ParticipantWearOrderDto(2, "T-shirt-Sort", "M", 100, true),
            ],
            participant.Details!.WearOrders);
    }

    [Fact]
    public async Task Get_FillsTheHeltestyrkenTilmeldingerBoxByDayAndTime()
    {
        // The previous system visdeltager's .gdsbox: the category (none for "any", which the box shows as "Alle") and "Onsdag 7-12";
        // by day and time instead of the previous system's text order (changed 2026-11-26)
        using var db = CreateDbContext();
        await AddAsync(db, 1);
        db.ParticipantHeroAvailability.AddRange(
            new ParticipantHeroAvailability { ParticipantId = 1, Date = new DateOnly(2027, 3, 24), Period = HeroPeriod.Afternoon, CategoryId = 5 },
            new ParticipantHeroAvailability { ParticipantId = 1, Date = new DateOnly(2027, 3, 24), Period = HeroPeriod.Morning });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();

        var participant = Ok(await CreateController(db).Get(1));

        Assert.Equal(
            [
                new ParticipantHeroSignupDto(null, new DateOnly(2027, 3, 24), "7-12"),
                new ParticipantHeroSignupDto("Brandvagt", new DateOnly(2027, 3, 24), "12-17"),
            ],
            participant.Programme!.HeroSignups);
    }

    [Fact]
    public async Task Delete_RemovesTheParticipantsHeroAvailability()
    {
        // The previous system Deltagere::delete calls removeDiySignup
        using var db = CreateDbContext();
        await AddAsync(db, 1, p => p.IsAnnulled = true);
        await AddAsync(db, 2);
        db.ParticipantHeroAvailability.AddRange(
            new ParticipantHeroAvailability { ParticipantId = 1, Date = new DateOnly(2027, 3, 24), Period = HeroPeriod.Morning },
            new ParticipantHeroAvailability { ParticipantId = 2, Date = new DateOnly(2027, 3, 24), Period = HeroPeriod.Morning });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();

        Assert.IsType<OkObjectResult>(await CreateController(db).Delete(1));

        Assert.Equal([2], db.ParticipantHeroAvailability.Select(a => a.ParticipantId));
    }

    [Fact]
    public async Task Search_TheHeltestyrkenTilmeldtColumnSaysWhetherTheParticipantCanHelp()
    {
        // The previous system has_hero_signup ("Heltestyrken, tilmeldt"): Ja when the participant has any period
        using var db = CreateDbContext();
        await AddAsync(db, 1);
        await AddAsync(db, 2);
        db.ParticipantHeroAvailability.Add(
            new ParticipantHeroAvailability { ParticipantId = 2, Date = new DateOnly(2027, 3, 24), Period = HeroPeriod.Evening, CategoryId = 1 });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();

        var result = Ok(await CreateController(db).Search(new SearchParticipantsDto(null, ["hasHeroSignup"])));

        Assert.Equal([false, true], result.Rows.Select(r => r.Values["hasHeroSignup"]));
    }

    [Fact]
    public async Task Delete_RemovesTheParticipantsWearOrders()
    {
        // The previous system Deltagere::delete calls removeAllWear
        using var db = CreateDbContext();
        await AddAsync(db, 1, p => p.IsAnnulled = true);
        await AddAsync(db, 2);
        await AddWearAsync(db);
        db.ParticipantWearOrders.AddRange(
            new ParticipantWearOrder { ParticipantId = 1, WearPriceId = 1, Amount = 1 },
            new ParticipantWearOrder { ParticipantId = 2, WearPriceId = 1, Amount = 1 });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();

        Assert.IsType<OkObjectResult>(await CreateController(db).Delete(1));

        Assert.Equal([2], db.ParticipantWearOrders.Select(o => o.ParticipantId));
    }


    [PostgresFact]
    public async Task Delete_DoesNotLeaveAnUnresolvedHostedInvoiceWithoutItsParticipant()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(ct);
        await using var db = new FastasysDbContext(database.Options);
        await AddAsync(db, 1, p => p.IsAnnulled = true);
        db.Payments.Add(new Payment
        {
            ParticipantId = 1,
            TransactionId = "FS-pending",
            PaymentProvider = "ForeningLet",
            ProviderAccountReference = "fixture",
            ProviderInvoiceId = "123",
            Amount = 600
        });
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        Assert.IsType<ConflictObjectResult>(await CreateController(db).Delete(1));
        Assert.Single(await db.Participants.AsNoTracking().ToListAsync(ct));
        Assert.Single(await db.Payments.AsNoTracking().ToListAsync(ct));
    }

    [Fact]
    public async Task Delete_RemovesAnAnnulledParticipantAndTheirSeats()
    {
        using var db = CreateDbContext();
        await AddAsync(db, 1, p => p.IsAnnulled = true);
        var activity = new Activity { Title = "Spil", MaxPlayersPerTeam = 4 };
        var room = new Room { Name = "Lokale" };
        db.AddRange(activity, room);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var schedule = new Schedule { ActivityId = activity.Id, StartTime = DateTime.UtcNow, EndTime = DateTime.UtcNow.AddHours(1) };
        db.Add(schedule);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var run = new Run { ScheduleId = schedule.Id, Number = 1, RoomId = room.Id };
        db.Add(run);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.Add(new RunSeat { RunId = run.Id, SeatNumber = 1, ParticipantId = 1, Role = RunSeatRole.Player });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();

        var result = await CreateController(db).Delete(1);

        Assert.IsType<OkObjectResult>(result);
        Assert.Empty(db.Participants);
        Assert.Empty(db.RunSeats);
    }
}
