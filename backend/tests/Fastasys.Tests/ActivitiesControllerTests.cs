using Fastasys.ApiService.Workflows.Programme;
using Fastasys.ApiService.Modules.Activities.Karma;
using Fastasys.ApiService.Modules.Activities.Catalog;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.Tests.testHelpers;
using Fastasys.ApiService.Services;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Fastasys.Tests;

// Pins the previous system behaviour of aktivitet/visalle, aktivitet/vis, aktivitet/opret, aktivitet/edit and aktivitet/slet.
public class ActivitiesControllerTests
{
    private static ActivitiesController CreateController(FastasysDbContext db) =>
        new(db, NullLogger<ActivitiesController>.Instance, new KarmaService(db), TestRoomFacts.Booking(db), ParticipantModuleTestServices.Resolve<IActivityScheduleReferences>(db), ParticipantModuleTestServices.Resolve<ProgrammeConflicts>(db), ActivityModuleTestServices.Catalog(db), ActivityModuleTestServices.Schedules(db)) { ControllerContext = TeamPlacementTestContext.Create() };

    private static T ValidDto<T>() where T : ActivityFieldsDto, new() => new T
    {
        Title = "Testscenarie",
        TitleEnglish = "Test scenario",
        Author = "Test Forfatter",
        Type = ActivityType.Scenario,
        DescriptionDanish = "Dansk foromtale",
        DescriptionEnglish = "English blurb",
        Note = "Intern note",
        DurationHours = 4.5m,
        MinPlayersPerTeam = 3,
        MaxPlayersPerTeam = 5,
        GameMastersPerTeam = 1,
        Price = 30,
        MaxSignups = 40,
        MinAge = 13,
        CanSignUp = true,
        IsHidden = false,
        IsRoomExclusive = true,
        IsTimeExclusive = false,
        IsReplayable = false,
        PlayerLanguage = ActivityLanguage.DanishAndEnglish,
        GameMasterLanguage = ActivityLanguage.English,
        KarmaType = KarmaType.Medium,
        AutoSignupCategory = AutoSignupCategory.Author,
        WordPressId = 1234
    };

    private static CreateActivityDto ValidCreate() => ValidDto<CreateActivityDto>();

    private static UpdateActivityDto ValidUpdate() => ValidDto<UpdateActivityDto>();

    [PostgresFact]
    public async Task ContentWarningsUsePlainTextAndAreOnlyClearedWhenExplicitlySubmitted()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var controller = CreateController(db);
        var created = await controller.Create(ValidCreate() with
        {
            ContentWarningsDanish = " Mørke \r\n\r\n Høje lyde ",
            ContentWarningsEnglish = "Darkness",
        });
        var dto = Assert.IsType<ActivityDto>(Assert.IsType<CreatedAtActionResult>(created.Result).Value);
        Assert.Equal("Mørke\nHøje lyde", dto.ContentWarningsDanish);
        Assert.Equal("Darkness", dto.ContentWarningsEnglish);

        var legacyUpdate = await controller.Update(dto.Id, ValidUpdate());
        var retained = Assert.IsType<ActivityDto>(Assert.IsType<OkObjectResult>(legacyUpdate.Result).Value);
        Assert.Equal(dto.ContentWarningsDanish, retained.ContentWarningsDanish);
        Assert.Equal(dto.ContentWarningsEnglish, retained.ContentWarningsEnglish);

        var clear = await controller.Update(dto.Id, ValidUpdate() with { ContentWarningsDanish = "" });
        var cleared = Assert.IsType<ActivityDto>(Assert.IsType<OkObjectResult>(clear.Result).Value);
        Assert.Empty(cleared.ContentWarningsDanish);
        Assert.Equal("Darkness", cleared.ContentWarningsEnglish);
    }

    [PostgresFact]
    public async Task RejectsContentWarningsExceedingTheLimit()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var result = await CreateController(db).Create(ValidCreate() with
        {
            ContentWarningsEnglish = new string('x', Activity.ContentWarningsLimit + 1),
        });
        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [PostgresFact]
    public async Task GetAll_ReturnsHiddenActivitiesToo()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        db.Activities.AddRange(
            new Activity { Title = "Synlig" },
            new Activity { Title = "Skjult", IsHidden = true, CanSignUp = false });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var result = await CreateController(db).GetAll();

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var list = Assert.IsAssignableFrom<IEnumerable<ActivitySummaryDto>>(ok.Value);
        Assert.Equal(2, list.Count());
    }

    [PostgresFact]
    public async Task GetAll_SortsTitlesLikePhpStrcmp()
    {
        // strcmp compares bytes: uppercase before lowercase, and Å/Æ/Ø after z in code point order (Å, Æ, Ø),
        // not in Danish alphabetical order (Æ, Ø, Å).
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        foreach (var title in new[] { "Ørneredet", "beta", "Åen", "alpha", "Æblerov", "Beta" })
        {
            db.Activities.Add(new Activity { Title = title });
        }
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var result = await CreateController(db).GetAll();

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var titles = Assert.IsAssignableFrom<IEnumerable<ActivitySummaryDto>>(ok.Value).Select(a => a.Title);
        Assert.Equal(new[] { "Beta", "alpha", "beta", "Åen", "Æblerov", "Ørneredet" }, titles);
    }

    [PostgresFact]
    public async Task Get_UnknownId_ReturnsNotFound()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);

        var result = await CreateController(db).Get(999);

        Assert.IsType<NotFoundObjectResult>(result.Result);
    }

    [PostgresFact]
    public async Task Create_StoresEveryFormField()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var dto = ValidCreate();

        var result = await CreateController(db).Create(dto);

        var created = Assert.IsType<CreatedAtActionResult>(result.Result);
        var returned = Assert.IsType<ActivityDto>(created.Value);
        var stored = await db.Activities.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(stored.Id, returned.Id);
        Assert.Equal("Testscenarie", stored.Title);
        Assert.Equal("Test scenario", stored.TitleEnglish);
        Assert.Equal("Test Forfatter", stored.Author);
        Assert.Equal(ActivityType.Scenario, stored.Type);
        Assert.Equal("Dansk foromtale", stored.DescriptionDanish);
        Assert.Equal("English blurb", stored.DescriptionEnglish);
        Assert.Equal("Intern note", stored.Note);
        Assert.Equal(4.5m, stored.DurationHours);
        Assert.Equal(3, stored.MinPlayersPerTeam);
        Assert.Equal(5, stored.MaxPlayersPerTeam);
        Assert.Equal(1, stored.GameMastersPerTeam);
        Assert.Equal(30, stored.Price);
        Assert.Equal(40, stored.MaxSignups);
        Assert.Equal(13, stored.MinAge);
        Assert.True(stored.CanSignUp);
        Assert.False(stored.IsHidden);
        Assert.True(stored.IsRoomExclusive);
        Assert.False(stored.IsTimeExclusive);
        Assert.False(stored.IsReplayable);
        Assert.Equal(ActivityLanguage.DanishAndEnglish, stored.PlayerLanguage);
        Assert.Equal(ActivityLanguage.English, stored.GameMasterLanguage);
        Assert.Equal(KarmaType.Medium, stored.KarmaType);
        Assert.Equal(AutoSignupCategory.Author, stored.AutoSignupCategory);
        Assert.Equal(1234, stored.WordPressId);
    }

    [PostgresFact]
    public async Task Create_SetsUpdatedAt()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var before = DateTimeOffset.UtcNow;

        await CreateController(db).Create(ValidCreate());

        var stored = await db.Activities.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
        Assert.InRange(stored.UpdatedAt, before, DateTimeOffset.UtcNow);
    }

    [PostgresFact]
    public async Task Create_LeavesTeasersEmpty()
    {
        // Older clients can still omit both optional teasers.
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);

        await CreateController(db).Create(ValidCreate());

        var stored = await db.Activities.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(string.Empty, stored.TeaserDanish);
        Assert.Equal(string.Empty, stored.TeaserEnglish);
    }

    [PostgresTheory]
    [InlineData(null, null)]
    [InlineData(0, null)]
    [InlineData(1, 1)]
    [InlineData(200, 200)]
    public async Task Create_AgeZeroOrEmptyMeansNoRequirement(int? posted, int? expected)
    {
        // The previous system: empty($post->min_age) removes the requirement, and empty("0") is true.
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);

        await CreateController(db).Create(ValidCreate() with { MinAge = posted });

        var stored = await db.Activities.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(expected, stored.MinAge);
    }

    [PostgresTheory]
    [InlineData(null, null)]
    [InlineData(0, null)]
    [InlineData(13, 13)]
    [InlineData(200, 200)]
    public async Task Create_MaximumAgeRoundTrips(int? posted, int? expected)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var created = await CreateController(db).Create(ValidCreate() with { MinAge = 6, MaxAge = posted });
        var result = Assert.IsType<ActivityDto>(Assert.IsType<CreatedAtActionResult>(created.Result).Value);
        Assert.Equal(expected, result.MaxAge);
        var stored = await db.Activities.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(expected, stored.MaxAge);
    }

    [PostgresTheory]
    [InlineData(-1)]
    [InlineData(201)]
    [InlineData(5)]
    public async Task Create_RejectsInvalidMaximumAge(int age)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var result = await CreateController(db).Create(ValidCreate() with { MinAge = 6, MaxAge = age });
        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Empty(db.Activities);
    }

    [PostgresTheory]
    [InlineData(-1)]
    [InlineData(201)]
    public async Task Create_RejectsAgeOutsideFormLimits(int age)
    {
        // The previous system form uses <input type="number" min="0" max="200"> for the age.
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);

        var result = await CreateController(db).Create(ValidCreate() with { MinAge = age });

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Empty(db.Activities);
    }

    [PostgresTheory]
    [InlineData(0)]
    [InlineData(1000)]
    public async Task Create_AcceptsMaxSignupsWithinFormLimits(int maxSignups)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);

        var result = await CreateController(db).Create(ValidCreate() with { MaxSignups = maxSignups });

        Assert.IsType<CreatedAtActionResult>(result.Result);
    }

    [PostgresTheory]
    [InlineData(-1)]
    [InlineData(1001)]
    public async Task Create_RejectsMaxSignupsOutsideFormLimits(int maxSignups)
    {
        // The previous system form uses <input type="number" min="0" max="1000"> for max tilmeldinger.
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);

        var result = await CreateController(db).Create(ValidCreate() with { MaxSignups = maxSignups });

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [PostgresFact]
    public async Task Create_AllowsEmptyTextFields()
    {
        // The previous system has no required fields on the activity form.
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var dto = ValidCreate() with { Title = null, TitleEnglish = "", Author = null, DescriptionDanish = null, DescriptionEnglish = null, Note = null };

        var result = await CreateController(db).Create(dto);

        Assert.IsType<CreatedAtActionResult>(result.Result);
        var stored = await db.Activities.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(string.Empty, stored.Title);
        Assert.Equal(string.Empty, stored.Note);
    }

    [PostgresFact]
    public async Task Create_RejectsTitleLongerThanColumn()
    {
        // aktiviteter.navn / title_en / author are varchar(256)
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var controller = CreateController(db);
        var tooLong = new string('x', 257);

        Assert.IsType<BadRequestObjectResult>((await controller.Create(ValidCreate() with { Title = tooLong })).Result);
        Assert.IsType<BadRequestObjectResult>((await controller.Create(ValidCreate() with { TitleEnglish = tooLong })).Result);
        Assert.IsType<BadRequestObjectResult>((await controller.Create(ValidCreate() with { Author = tooLong })).Result);
        Assert.IsType<CreatedAtActionResult>((await controller.Create(ValidCreate() with { Title = new string('x', 256) })).Result);
    }

    [PostgresFact]
    public async Task Create_RejectsUndefinedEnumValues()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var controller = CreateController(db);

        Assert.IsType<BadRequestObjectResult>((await controller.Create(ValidCreate() with { Type = (ActivityType)99 })).Result);
        Assert.IsType<BadRequestObjectResult>((await controller.Create(ValidCreate() with { KarmaType = (KarmaType)4 })).Result);
        Assert.IsType<BadRequestObjectResult>((await controller.Create(ValidCreate() with { PlayerLanguage = (ActivityLanguage)9 })).Result);
        Assert.IsType<BadRequestObjectResult>((await controller.Create(ValidCreate() with { AutoSignupCategory = (AutoSignupCategory)9 })).Result);
    }

    [PostgresFact]
    public async Task Update_ReplacesFormFields_KeepsTeasers_RefreshesUpdatedAt()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var old = DateTimeOffset.UtcNow.AddDays(-3);
        var activity = new Activity
        {
            Title = "Gammel titel",
            TeaserDanish = "Dansk teaser",
            TeaserEnglish = "English teaser",
            UpdatedAt = old
        };
        db.Activities.Add(activity);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var result = await CreateController(db).Update(activity.Id, ValidUpdate() with { Title = "Ny titel", Type = ActivityType.Quest });

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var returned = Assert.IsType<ActivityDto>(ok.Value);
        Assert.Equal("Ny titel", returned.Title);
        Assert.Equal(ActivityType.Quest, returned.Type);
        Assert.Equal("Dansk teaser", returned.TeaserDanish);
        Assert.Equal("English teaser", returned.TeaserEnglish);
        Assert.True(returned.UpdatedAt > old);

        var edited = await CreateController(db).Update(activity.Id, ValidUpdate() with
        {
            TeaserDanish = "",
            TeaserEnglish = "New teaser"
        });
        var editedDto = Assert.IsType<ActivityDto>(Assert.IsType<OkObjectResult>(edited.Result).Value);
        Assert.Equal("", editedDto.TeaserDanish);
        Assert.Equal("New teaser", editedDto.TeaserEnglish);
    }

    [PostgresFact]
    public async Task Update_EmptyAgeRemovesExistingRequirement()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = new Activity { Title = "Med alder", MinAge = 15 };
        db.Activities.Add(activity);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateController(db).Update(activity.Id, ValidUpdate() with { MinAge = 0 });

        var stored = await db.Activities.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
        Assert.Null(stored.MinAge);
    }

    [PostgresFact]
    public async Task Update_OmittedMaximumAgePreservesExistingRestriction()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = new Activity { Title = "Age", MinAge = 6, MaxAge = 12 };
        db.Activities.Add(activity);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var controller = CreateController(db);
        var invalid = await controller.Update(activity.Id, ValidUpdate() with { MinAge = 13 });
        Assert.IsType<BadRequestObjectResult>(invalid.Result);
        var jsonOptions = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
        var json = System.Text.Json.JsonSerializer.SerializeToNode(ValidUpdate() with { MinAge = 6 }, jsonOptions)!.AsObject();
        json.Remove("maxAge");
        var omitted = System.Text.Json.JsonSerializer.Deserialize<UpdateActivityDto>(json.ToJsonString(), jsonOptions)!;
        var updated = await controller.Update(activity.Id, omitted);
        Assert.IsType<OkObjectResult>(updated.Result);
        Assert.Equal(12, (await db.Activities.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).MaxAge);
    }

    [PostgresTheory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(14)]
    public async Task Update_ExplicitMaximumAgeMayClearOrReplaceRestriction(int? posted)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = new Activity { Title = "Age", MinAge = 6, MaxAge = 12 };
        db.Activities.Add(activity);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var options = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
        var json = System.Text.Json.JsonSerializer.Serialize(ValidUpdate() with { MinAge = 6, MaxAge = posted }, options);
        var supplied = System.Text.Json.JsonSerializer.Deserialize<UpdateActivityDto>(json, options)!;
        var updated = await CreateController(db).Update(activity.Id, supplied);
        Assert.IsType<OkObjectResult>(updated.Result);
        Assert.Equal(posted == 0 ? null : posted, (await db.Activities.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).MaxAge);
    }

    [PostgresFact]
    public async Task Update_UnknownId_ReturnsNotFound()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);

        var result = await CreateController(db).Update(999, ValidUpdate());

        Assert.IsType<NotFoundObjectResult>(result.Result);
    }

    [PostgresFact]
    public async Task Update_InvalidInput_ReturnsBadRequest_AndChangesNothing()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = new Activity { Title = "Uændret", MaxSignups = 5 };
        db.Activities.Add(activity);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var result = await CreateController(db).Update(activity.Id, ValidUpdate() with { Title = "Ændret", MaxSignups = 5000 });

        Assert.IsType<BadRequestObjectResult>(result.Result);
        var stored = await db.Activities.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal("Uændret", stored.Title);
    }

    [PostgresFact]
    public async Task Delete_ActivityWithoutSchedules_IsRemoved()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = new Activity { Title = "Slet mig" };
        db.Activities.Add(activity);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var result = await CreateController(db).Delete(activity.Id);

        Assert.IsType<OkObjectResult>(result);
        Assert.Empty(db.Activities);
    }

    [PostgresFact]
    public async Task Delete_ActivityWithSchedules_IsRefused()
    {
        // The previous system: afviklinger.aktivitet_id has no ON DELETE CASCADE, so the delete fails and the activity stays.
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);
        var activity = new Activity { Title = "Har afviklinger" };
        db.Activities.Add(activity);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.Schedules.Add(new Schedule
        {
            ActivityId = activity.Id,
            StartTime = new DateTime(2027, 4, 1, 9, 0, 0, DateTimeKind.Utc),
            EndTime = new DateTime(2027, 4, 1, 13, 0, 0, DateTimeKind.Utc)
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var result = await CreateController(db).Delete(activity.Id);

        Assert.IsType<ConflictObjectResult>(result);
        Assert.Single(db.Activities);
        Assert.Single(db.Schedules);
    }

    [PostgresFact]
    public async Task Delete_UnknownId_ReturnsNotFound()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(TestContext.Current.CancellationToken);
        await using var db = new FastasysDbContext(database.Options);

        var result = await CreateController(db).Delete(999);

        Assert.IsType<NotFoundObjectResult>(result);
    }

    [PostgresFact]
    public void KarmaType_KeepsLegacyNumericValues()
    {
        // KARMATYPE_BIG = 1, KARMATYPE_MEDIUM = 2, KARMATYPE_SMALL = 3, 0 = none; used by the karma calculation.
        Assert.Equal(0, (int)KarmaType.None);
        Assert.Equal(1, (int)KarmaType.Big);
        Assert.Equal(2, (int)KarmaType.Medium);
        Assert.Equal(3, (int)KarmaType.Small);
    }
}
