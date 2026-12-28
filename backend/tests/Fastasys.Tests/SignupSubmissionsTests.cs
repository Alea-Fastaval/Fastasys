using Fastasys.ApiService.Modules.Signup.Submissions;
using System.Security.Claims;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Fastasys.Tests.testHelpers;

namespace Fastasys.Tests;

// The page of unconfirmed signups (agreed 2026-12-07): signup_form_edit may list them with the name and email from the
// signup's data, and delete one or all of them; confirmed signups are never listed or deleted.
public class SignupSubmissionsTests(TestWebApplicationFactory factory) : IClassFixture<TestWebApplicationFactory>
{
    private const string Url = "/api/management/signup-submissions";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class ListLogger : ILogger<SignupSubmissionsController>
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
    [InlineData("participant_edit", false, HttpStatusCode.Forbidden)]
    [InlineData("signup_stats_view", false, HttpStatusCode.Forbidden)]
    [InlineData("signup_form_edit", false, HttpStatusCode.OK)]
    [InlineData("unrelated", true, HttpStatusCode.OK)]
    public async Task ThePageRequiresSignupFormEdit(string? privilege, bool admin, HttpStatusCode expected)
    {
        using var client = await ClientAsync(privilege, admin);
        Assert.Equal(expected, (await client.GetAsync(Url, Ct)).StatusCode);

        // A missing signup, so nothing in the shared database is deleted
        var deleted = (await client.DeleteAsync($"{Url}/999999", Ct)).StatusCode;
        Assert.Equal(expected == HttpStatusCode.OK ? HttpStatusCode.NotFound : expected, deleted);
        if (expected != HttpStatusCode.OK)
            Assert.Equal(expected, (await client.DeleteAsync(Url, Ct)).StatusCode);
    }

    private static FastasysDbContext NewDb() =>
        new(new DbContextOptionsBuilder<FastasysDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static SignupSubmissionsController Controller(FastasysDbContext db, ListLogger logger) =>
        new(new SignupSubmissionTestServices(db), logger)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "42")])),
                },
            },
        };

    private static SignupSubmission Submission(
        int id,
        string data,
        DateTime createdAt,
        bool confirmed = false,
        int? participantId = null,
        string language = "da"
    ) =>
        new()
        {
            Id = id,
            Token = new string((char)('a' + id), SignupSubmission.TokenLength),
            Data = data,
            Language = language,
            ParticipantId = participantId,
            CreatedAt = createdAt,
            ConfirmedAt = confirmed ? createdAt.AddMinutes(5) : null,
        };

    [Fact]
    public async Task ListsOnlyUnconfirmedSignups_NewestFirst_WithTheNameAndEmailFromTheData()
    {
        using var db = NewDb();
        db.Participants.Add(
            new Participant
            {
                Id = 7,
                FirstName = "Kim",
                LastName = "Testesen",
            }
        );
        db.SignupSubmissions.AddRange(
            Submission(
                1,
                """{"practical":{"participant":"Deltager","fornavn":" Alma ","efternavn":"Eksempel","email":"alma@example.com"}}""",
                new DateTime(2027, 2, 1, 9, 0, 0, DateTimeKind.Utc)
            ),
            // The nickname is the shown name; an edit of participant 7, in English
            Submission(
                2,
                """{"practical":{"fornavn":"Bo","efternavn":"Prøve","nickname":"Bobo","email":"bo@example.com"}}""",
                new DateTime(2027, 2, 3, 9, 0, 0, DateTimeKind.Utc),
                participantId: 7,
                language: "en"
            ),
            // Confirmed: a participant now, so it isn't listed
            Submission(
                3,
                """{"practical":{"fornavn":"Cia","email":"cia@example.com"}}""",
                new DateTime(2027, 2, 4, 9, 0, 0, DateTimeKind.Utc),
                confirmed: true
            ),
            // The first page with a value wins; an empty value or a list doesn't count
            Submission(
                4,
                """{"practical":{"fornavn":"","email":["x"]},"junior":{"fornavn":"Dan","email":"dan@example.com"},"other":{"fornavn":"Ignored"}}""",
                new DateTime(2027, 2, 2, 9, 0, 0, DateTimeKind.Utc)
            ),
            // No names in the data
            Submission(5, "{}", new DateTime(2027, 2, 2, 8, 0, 0, DateTimeKind.Utc))
        );
        await db.SaveChangesAsync(Ct);

        var result = await Controller(db, new ListLogger()).GetAll(Ct);
        var list = Assert.IsType<List<SignupSubmissionDto>>(Assert.IsType<OkObjectResult>(result.Result).Value);

        Assert.Equal([2, 4, 5, 1], list.Select(submission => submission.Id));
        Assert.Equal(
            new SignupSubmissionDto(2, new DateTime(2027, 2, 3, 9, 0, 0), "en", 7, "Bobo", "bo@example.com"),
            list[0]
        );
        Assert.Equal(DateTimeKind.Utc, list[0].CreatedAt.Kind);
        Assert.Equal(("Dan", "dan@example.com"), (list[1].Name, list[1].Email));
        Assert.Equal(("", ""), (list[2].Name, list[2].Email));
        Assert.Equal(
            ("Alma Eksempel", "alma@example.com", (int?)null),
            (list[3].Name, list[3].Email, list[3].ParticipantId)
        );
    }

    [Fact]
    public async Task DeletesOneUnconfirmedSignup_ButNeverAConfirmedOne()
    {
        using var db = NewDb();
        var at = new DateTime(2027, 2, 1, 9, 0, 0, DateTimeKind.Utc);
        db.SignupSubmissions.AddRange(
            Submission(1, "{}", at),
            Submission(2, "{}", at),
            Submission(3, "{}", at, confirmed: true)
        );
        await db.SaveChangesAsync(Ct);
        var logger = new ListLogger();
        var controller = Controller(db, logger);

        Assert.IsType<NoContentResult>(await controller.Delete(1, Ct));
        Assert.Equal("Unconfirmed signup submission 1 deleted by user 42", Assert.Single(logger.Messages));

        Assert.IsType<NotFoundResult>(await controller.Delete(1, Ct));
        Assert.IsType<NotFoundResult>(await controller.Delete(3, Ct));
        Assert.Single(logger.Messages);
        Assert.Equal([2, 3], await db.SignupSubmissions.OrderBy(s => s.Id).Select(s => s.Id).ToListAsync(Ct));
    }

    [Fact]
    public async Task DeletesAllUnconfirmedSignups_AndKeepsTheConfirmedOnes()
    {
        using var db = NewDb();
        var at = new DateTime(2027, 2, 1, 9, 0, 0, DateTimeKind.Utc);
        db.Participants.Add(
            new Participant
            {
                Id = 7,
                FirstName = "Kim",
                LastName = "Testesen",
            }
        );
        db.SignupSubmissions.AddRange(
            Submission(1, "{}", at),
            Submission(2, "{}", at, participantId: 7),
            Submission(3, "{}", at, confirmed: true, participantId: 7)
        );
        await db.SaveChangesAsync(Ct);
        var logger = new ListLogger();
        var controller = Controller(db, logger);

        var result = await controller.DeleteAll(Ct);
        Assert.Equal(
            2,
            Assert.IsType<DeletedSignupSubmissionsDto>(Assert.IsType<OkObjectResult>(result.Result).Value).Deleted
        );
        Assert.Equal("2 unconfirmed signup submissions deleted by user 42", Assert.Single(logger.Messages));
        Assert.Equal([3], await db.SignupSubmissions.Select(s => s.Id).ToListAsync(Ct));
        // The participant an edit belonged to stays
        Assert.True(await db.Participants.AnyAsync(p => p.Id == 7, Ct));

        // Nothing left to delete
        result = await controller.DeleteAll(Ct);
        Assert.Equal(
            0,
            Assert.IsType<DeletedSignupSubmissionsDto>(Assert.IsType<OkObjectResult>(result.Result).Value).Deleted
        );
    }
}
