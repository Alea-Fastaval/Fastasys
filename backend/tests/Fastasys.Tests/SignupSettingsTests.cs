using Fastasys.Modules.Signup;
using Fastasys.ApiService.Modules.Signup.Settings;
using Fastasys.ApiService.Modules.Signup.Contracts;
using System.Net.Http.Json;
using System.Security.Claims;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Fastasys.Tests.testHelpers;

namespace Fastasys.Tests;

// Signup editors can set the calendar; anyone can read its current state.
public class SignupSettingsTests(TestWebApplicationFactory factory) : IClassFixture<TestWebApplicationFactory>
{
    private const string Url = "/api/management/signup-settings";
    private const string StatusUrl = "/api/signup/status";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class ListLogger : ILogger<SignupSettingsController>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) => Messages.Add(formatter(state, exception));
    }

    private Task<HttpClient> ClientAsync(string? privilege, bool admin = false) =>
        new TestHelper(factory).CreateClientAsync(privilege, admin);

    [Theory]
    [InlineData(null, false, HttpStatusCode.Unauthorized)]
    [InlineData("participant_view", false, HttpStatusCode.Forbidden)]
    [InlineData("activity_edit", false, HttpStatusCode.Forbidden)]
    [InlineData("signup_stats_view", false, HttpStatusCode.Forbidden)]
    [InlineData("signup_form_edit", false, HttpStatusCode.OK)]
    [InlineData("unrelated", true, HttpStatusCode.OK)]
    public async Task EditingTheScheduleRequiresSignupFormEdit(string? privilege, bool admin, HttpStatusCode expected)
    {
        using var client = await ClientAsync(privilege, admin);
        Assert.Equal(expected, (await client.GetAsync(Url, Ct)).StatusCode);
        if (expected != HttpStatusCode.OK)
        {
            Assert.Equal(expected, (await client.PutAsJsonAsync(Url + "/dates", Dates(), Ct)).StatusCode);
        }
    }

    [Fact]
    public async Task AnyoneMayReadTheStatus()
    {
        using var client = factory.CreateClient();
        var response = await client.GetAsync(StatusUrl, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(await response.Content.ReadFromJsonAsync<SignupStatusDto>(Ct));
    }

    [Fact]
    public async Task PublicReleaseRequiresActiveAdminAndCurrentCalendarAndProtectsDirectPublicRequests()
    {
        using var app = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddSingleton<TimeProvider>(new TestClock(new(2027, 2, 20, 12, 0, 0, TimeSpan.Zero)))));
        var helper = new TestHelper(app);
        using var admin = await helper.CreateAdminClientAsync();
        using var editor = await helper.CreateClientWithPrivilegeAsync("signup_form_edit");
        using var publicClient = app.CreateClient();
        var dates = await admin.PutAsJsonAsync(Url + "/dates", Dates(), Ct);
        dates.EnsureSuccessStatusCode();
        var saved = (await dates.Content.ReadFromJsonAsync<SignupSettingsDto>(Ct))!;
        Assert.True(saved.Status.IsSignupOpen); // The dates alone must not release signup.
        Assert.False(saved.Status.PublicSignupReleased);
        async Task<SignupStatusDto> Status() => (await publicClient.GetFromJsonAsync<SignupStatusDto>(StatusUrl, Ct))!;
        Assert.False((await Status()).PublicSignupReleased);

        var release = new UpdateSignupPublicReleaseDto(true, saved.PublicReleaseRevision, saved.DatesRevision);
        Assert.Equal(HttpStatusCode.Unauthorized, (await publicClient.PutAsJsonAsync(Url + "/public-release", release, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.PutAsJsonAsync(Url + "/public-release", release, Ct)).StatusCode);
        async Task AssertClosed()
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await publicClient.PostAsJsonAsync("/api/signup/quote", new { signup = new { }, lang = "da" }, Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await publicClient.PostAsJsonAsync("/api/signup/submit", new { signup = new { }, lang = "da" }, Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await publicClient.PostAsJsonAsync("/api/signup/confirm", new { token = "not-a-token" }, Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await publicClient.PostAsJsonAsync("/api/signup/load", new { id = "1", password = "123456" }, Ct)).StatusCode);
        }
        await AssertClosed();

        var approved = await admin.PutAsJsonAsync(Url + "/public-release", release, Ct);
        approved.EnsureSuccessStatusCode();
        var approvedSettings = (await approved.Content.ReadFromJsonAsync<SignupSettingsDto>(Ct))!;
        Assert.True(approvedSettings.Status.PublicSignupReleased);
        Assert.True((await Status()).PublicSignupReleased);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(Url + "/public-release", release, Ct)).StatusCode);

        // This is an administrative setting, not a generic form-config module.
        Assert.Equal(HttpStatusCode.NotFound, (await publicClient.GetAsync("/api/signup/config/public-release", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await editor.GetAsync("/api/management/signup-form/config/public-release", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await editor.PutAsJsonAsync("/api/management/signup-form/config/public-release/value", new { path = new[] { "enabled" }, value = true }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await publicClient.PostAsJsonAsync("/api/signup/quote", new { signup = new { }, lang = "invalid" }, Ct)).StatusCode);

        var updatedDates = await admin.PutAsJsonAsync(Url + "/dates", Dates() with
        { Revision = saved.DatesRevision, PayByDay = new DateOnly(2027, 3, 10) }, Ct);
        updatedDates.EnsureSuccessStatusCode();
        Assert.False((await Status()).PublicSignupReleased);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(Url + "/public-release",
            release with { ReleaseRevision = approvedSettings.PublicReleaseRevision }, Ct)).StatusCode);
        await AssertClosed();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        Assert.Empty(await db.SignupSubmissions.ToListAsync(Ct));
        Assert.Empty(await db.Participants.ToListAsync(Ct));
    }

    [Fact]
    public async Task TheOldSwitchCannotBeUpdated()
    {
        using var client = await ClientAsync("signup_form_edit");
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.PutAsJsonAsync(Url, new { isOpen = true }, Ct)).StatusCode);
    }

    [Fact]
    public async Task StatusFollowsTheSavedCopenhagenTimeAndClosesAfterTheLastDay()
    {
        using var db = CreateInMemory();
        var convention = Options.Create(new ConventionOptions { SignupStart = new DateOnly(2026, 12, 1) });
        var clock = new TestClock(new DateTimeOffset(2026, 11, 30, 22, 59, 59, TimeSpan.Zero));
        var logger = new ListLogger();
        var settings = CreateController(db, convention, clock, logger);
        var status = new SignupStatusController(new SignupStatusReader(db, convention, clock));
        async Task<SignupStatusDto> Status() => Value(await status.Get(Ct));

        // A legacy deployment date, without the legacy switch, cannot open a new installation.
        Assert.Null(Value(await settings.Get(Ct)).SignupStartLocal);
        Assert.False((await Status()).IsSignupOpen);

        var opening = new DateTime(2026, 12, 1, 0, 0, 0);
        var saved = Value(await settings.UpdateDates(Dates() with { SignupStartLocal = opening }, Ct));
        Assert.Equal(opening, saved.SignupStartLocal);
        Assert.Equal(DateTimeKind.Unspecified, saved.SignupStartLocal?.Kind);
        Assert.Equal(new DateTime(2026, 11, 30, 23, 0, 0, DateTimeKind.Utc), saved.Status.SignupOpensAt);
        Assert.False(saved.Status.IsSignupOpen);
        Assert.Equal("Signup dates updated by user 42", Assert.Single(logger.Messages));

        clock.Now = clock.Now.AddSeconds(1);
        Assert.True((await Status()).IsSignupOpen);
        Assert.False((await Status()).IsJuniorSignupOpen);
        clock.Now = new DateTimeOffset(2027, 2, 22, 9, 0, 0, TimeSpan.Zero);
        Assert.True((await Status()).IsJuniorSignupOpen);
        clock.Now = new DateTimeOffset(2027, 2, 28, 23, 0, 0, TimeSpan.Zero);
        Assert.True((await Status()).IsLateSignup);
        clock.Now = new DateTimeOffset(2027, 4, 5, 22, 0, 0, TimeSpan.Zero);
        var finished = await Status();
        Assert.True(finished.IsSignupFinished);
        Assert.False(finished.IsSignupOpen);
        Assert.False(finished.IsJuniorSignupOpen);
    }

    [Fact]
    public async Task SavingAnUnrelatedDateDoesNotArmPreviouslyClosedLegacyDates()
    {
        using var db = CreateInMemory();
        db.SignupSettings.Add(new SignupSettings
        {
            IsOpen = false,
            DatesRevision = 1,
            SignupStart = new DateOnly(2027, 2, 1),
            SignupEnd = new DateOnly(2027, 2, 28),
        });
        await db.SaveChangesAsync(Ct);
        var clock = new TestClock(new DateTimeOffset(2027, 2, 14, 12, 0, 0, TimeSpan.Zero));
        var settings = CreateController(db, Options.Create(new ConventionOptions()), clock, new ListLogger());
        var original = Value(await settings.Get(Ct));
        Assert.False(original.Status.IsSignupOpen);
        Assert.Null(original.SignupStartLocal);
        var saved = Value(await settings.UpdateDates(Dates() with
        {
            Revision = original.DatesRevision,
            SignupStartLocal = original.SignupStartLocal,
            PayByDay = new DateOnly(2027, 3, 30),
        }, Ct));
        Assert.False(saved.Status.IsSignupOpen);
        Assert.Null(saved.Status.SignupOpensAt);
        Assert.Equal(new DateOnly(2027, 3, 30), saved.Status.PayByDay);
    }

    [PostgresFact]
    public async Task UpgradeKeepsAnArmedLegacyScheduleAndPersistsExactNewOpeningTime()
    {
        await using var database = await PostgresTestDatabase.CreateAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261211213224_MakeSignupDatesEditable", Ct);
        await db.Database.ExecuteSqlRawAsync(
            """
            UPDATE signup_settings SET "IsOpen" = TRUE, "DatesRevision" = 1,
                "SignupStart" = '2027-02-18', "SignupEnd" = '2027-02-28'
            """,
            Ct
        );
        await migrator.MigrateAsync(cancellationToken: Ct);
        var defaults = Options.Create(new ConventionOptions { SignupStart = new DateOnly(2027, 3, 5) });
        var clock = new TestClock(new DateTimeOffset(2027, 2, 20, 12, 0, 0, TimeSpan.Zero));
        var settings = CreateController(db, defaults, clock, new ListLogger());
        var original = Value(await settings.Get(Ct));
        Assert.True(original.Status.IsSignupOpen);
        Assert.Equal(new DateTime(2027, 2, 18, 0, 0, 0), original.SignupStartLocal);
        Assert.Equal(1, original.DatesRevision);

        var opening = new DateTime(2027, 2, 20, 13, 30, 45);
        var update = Dates() with { Revision = 1, SignupStartLocal = opening };
        var saved = Value(await settings.UpdateDates(update, Ct));
        Assert.Equal(2, saved.DatesRevision);
        Assert.False(saved.Status.IsSignupOpen);
        Assert.Equal(new DateTime(2027, 2, 20, 12, 30, 45, DateTimeKind.Utc), saved.Status.SignupOpensAt);
        Assert.Equal(DateTimeKind.Unspecified, saved.JuniorSignupStartLocal!.Value.Kind);
        Assert.Equal(new DateTime(2027, 2, 22, 9, 0, 0, DateTimeKind.Utc), saved.Status.JuniorSignupStart);
        Assert.IsType<ConflictObjectResult>((await settings.UpdateDates(update, Ct)).Result);

        // A new DbContext (the next HTTP request) reads the saved settings and preserves seconds.
        await using var fresh = new FastasysDbContext(database.Options);
        var status = new SignupStatusController(new SignupStatusReader(fresh, defaults, clock));
        var reloaded = Value(await CreateController(fresh, defaults, clock, new ListLogger()).Get(Ct));
        Assert.Equal(opening, reloaded.SignupStartLocal);
        Assert.Equal(DateTimeKind.Unspecified, reloaded.SignupStartLocal?.Kind);
        Assert.Equal(new DateOnly(2027, 4, 1), reloaded.Status.ConventionStart);
        Assert.Null(reloaded.Status.PayByDay);

        clock.Now = new DateTimeOffset(2027, 2, 20, 12, 30, 44, TimeSpan.Zero);
        Assert.False(Value(await status.Get(Ct)).IsSignupOpen);
        clock.Now = clock.Now.AddSeconds(1);
        Assert.True(Value(await status.Get(Ct)).IsSignupOpen);

        // Clearing the date is explicit and must not restore the old deployment default.
        Value(await settings.UpdateDates(update with { Revision = 2, SignupStartLocal = null }, Ct));
        Assert.False(Value(await status.Get(Ct)).IsSignupOpen);
        Assert.Null(Value(await status.Get(Ct)).SignupOpensAt);
    }

    [Fact]
    public async Task InvalidRangesAndNonexistentOrNonLocalOpeningTimesAreRejected()
    {
        using var db = CreateInMemory();
        var controller = CreateController(db, Options.Create(new ConventionOptions()), TimeProvider.System, new ListLogger());
        Assert.IsType<BadRequestObjectResult>(
            (await controller.UpdateDates(Dates() with { SignupEnd = new DateOnly(2027, 2, 1) }, Ct)).Result
        );
        Assert.IsType<BadRequestObjectResult>(
            (await controller.UpdateDates(Dates() with { SignupStartLocal = DateTime.UtcNow }, Ct)).Result
        );
        Assert.IsType<BadRequestObjectResult>(
            (await controller.UpdateDates(Dates() with { JuniorSignupStartLocal = DateTime.UtcNow }, Ct)).Result
        );
        Assert.IsType<BadRequestObjectResult>(
            (await controller.UpdateDates(Dates() with
            {
                SignupStartLocal = new DateTime(2027, 3, 28, 2, 30, 0),
                SignupEnd = new DateOnly(2027, 4, 2),
            }, Ct)).Result
        );
        Assert.Empty(db.SignupSettings);
    }

    private static FastasysDbContext CreateInMemory() => new(
        new DbContextOptionsBuilder<FastasysDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options
    );

    private static SignupSettingsController CreateController(
        FastasysDbContext db, IOptions<ConventionOptions> convention, TimeProvider clock, ListLogger logger
    ) => new(new SignupSettingsOperations(new SignupFormData(db), convention, clock), logger)
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "42")])),
            },
        },
    };

    private static UpdateSignupDatesDto Dates() => new()
    {
        Revision = 0,
        SignupStartLocal = new DateTime(2027, 2, 18, 14, 30, 0),
        SignupEnd = new DateOnly(2027, 2, 28),
        JuniorSignupStartLocal = new DateTime(2027, 2, 22, 10, 0, 0),
        ConventionStart = new DateOnly(2027, 4, 1),
        ConventionEnd = new DateOnly(2027, 4, 5),
        PayByDay = null,
    };

    private static T Value<T>(ActionResult<T> result) =>
        Assert.IsType<T>(Assert.IsType<OkObjectResult>(result.Result).Value);
}
