using Fastasys.ApiService.Modules.Wear.Contracts;
using System.Net;
using System.Text.Json.Nodes;
using System.Text;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Fastasys.Tests;

// Pins api/signup/submit (the previous system SignupApiController::submitSignup), ported on 2026-12-06 as step 9b: a dry run that
// returns the errors and the price breakdown, and stores a signup without errors under a random token (S3).
public class SignupSubmitTests(TestWebApplicationFactory factory) : IClassFixture<TestWebApplicationFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static readonly ConventionOptions Convention = new()
    {
        Start = new DateOnly(2027, 3, 24),
        End = new DateOnly(2027, 3, 29),
        SignupStart = new DateOnly(2027, 2, 1),
        SignupEnd = new DateOnly(2027, 2, 28),
        JuniorSignupStart = new DateTime(2027, 2, 10, 19, 0, 0),
        PayByDay = new DateOnly(2027, 3, 30),
    };

    private static readonly DateTimeOffset OnTime = new(2027, 2, 15, 12, 0, 0, TimeSpan.Zero);

    private static readonly SignupPageDefinition Practical = new()
    {
        Order = 1,
        Sections =
        [
            new SignupSectionDefinition
            {
                Items =
                [
                    new SignupItemDefinition { FieldKey = "participant", Required = true },
                    new SignupItemDefinition { FieldKey = "fornavn", Required = true },
                    new SignupItemDefinition { FieldKey = "birthdate" },
                    new SignupItemDefinition { FieldKey = "gdpr_accept" },
                ],
            },
            new SignupSectionDefinition { Module = "pronouns" },
        ],
    };

    private static readonly SignupPageDefinition Entry = new()
    {
        Order = 2,
        Sections = [new SignupSectionDefinition { Items = [new SignupItemDefinition { FieldKey = "entry:partout" }] }],
    };

    private static async Task<FastasysDbContext> FormAsync(bool open = true)
    {
        var db = new FastasysDbContext(
            new DbContextOptionsBuilder<FastasysDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options
        );
        await db.Database.EnsureCreatedAsync(Ct);
        (await db.SignupSettings.SingleAsync(Ct)).IsOpen = open;
        db.SignupConfigModules.Add(
            new SignupConfigModule { Key = "main", Definition = """{"age_kid":15,"age_young":21}""" }
        );
        db.SignupFormPages.AddRange(
            new SignupFormPage { Key = "practical", Definition = SignupFormJson.Serialize(Practical) },
            new SignupFormPage { Key = "entry", Definition = SignupFormJson.Serialize(Entry) }
        );
        db.TicketTypes.Add(
            new TicketType
            {
                Id = 1,
                Name = "Indgang - Partout",
                Price = 400,
                Kind = TicketKind.Entrance,
                IsAllConvention = true,
                IsOfferedInSignup = true,
            }
        );
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        return db;
    }

    private static SignupController Signup(FastasysDbContext db) =>
        new(
            db,
            Options.Create(Convention),
            new TestClock(OnTime),
            new SignupPasswordGuard(Options.Create(new SignupClientOptions())),
            NullLogger<SignupController>.Instance,
            ParticipantModuleTestServices.Resolve<ITicketCatalog>(db),
            ParticipantModuleTestServices.Resolve<ITicketAssignmentWrites>(db), ParticipantModuleTestServices.Resolve<IFoodCatalog>(db), ParticipantModuleTestServices.Resolve<IFoodSignupWrites>(db), ParticipantModuleTestServices.Resolve<IWearCatalog>(db), ParticipantModuleTestServices.Resolve<IWearSignupWrites>(db)
        );

    private static JsonObject ValidSignup() =>
        new()
        {
            ["practical"] = new JsonObject
            {
                ["participant"] = "Deltager",
                ["fornavn"] = "Test",
                ["birthdate"] = "1990-05-01",
                ["gdpr_accept"] = "on",
                ["pronouns"] = "ask",
            },
            ["entry"] = new JsonObject { ["entry:partout"] = "on" },
        };

    private static SignupSubmitRequestDto Request(JsonObject? signup, string? language = "da") =>
        new() { Signup = signup, Language = language };

    private static (int Status, T Value) Result<T>(ActionResult<T> result)
    {
        var objectResult = Assert.IsAssignableFrom<ObjectResult>(result.Result);
        return (objectResult.StatusCode ?? 200, Assert.IsAssignableFrom<T>(objectResult.Value));
    }

    [Fact]
    public async Task AValidSignup_IsStored_UnderARandomToken()
    {
        // S3: the previous system named the file after the md5 of the signup and the time, and returned that as its hash
        using var db = await FormAsync();

        var (status, response) = Result(await Signup(db).Submit(Request(ValidSignup(), "en"), Ct));
        var (_, second) = Result(await Signup(db).Submit(Request(ValidSignup()), Ct));

        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Matches("^[0-9a-f]{64}$", response.Token);
        Assert.NotEqual(response.Token, second.Token);
        var stored = await db.SignupSubmissions.SingleAsync(s => s.Token == response.Token, Ct);
        Assert.Equal(ValidSignup().ToJsonString(), JsonNode.Parse(stored.Data)!.ToJsonString());
        Assert.Equal("en", stored.Language);
        Assert.Equal(OnTime.UtcDateTime, stored.CreatedAt);
        Assert.Null(stored.ParticipantId);
        Assert.Null(stored.ConfirmedAt);
    }

    [Fact]
    public async Task TheResult_UsesTheSignupResponseBreakdownAndTotal()
    {
        using var db = await FormAsync();

        var (_, response) = Result(await Signup(db).Submit(Request(ValidSignup()), Ct));

        Assert.Empty(response.Result.Errors);
        Assert.Equal(400, response.Result.Total);
        Assert.Equal(0, response.Result.Paid);
        Assert.Equal(
            """[{"key":"entry:partout","value":"on","price":400},{"key":"sub_total","value":400}]""",
            response.Result.Categories["entry"]!.ToJsonString()
        );
    }

    [Fact]
    public async Task ASignupWithErrors_IsABadRequest_AndNotStored()
    {
        // The previous system wrote every submit to a file; only a signup without errors is stored (S3)
        using var db = await FormAsync();
        var signup = ValidSignup();
        signup["practical"]!.AsObject().Remove("fornavn");

        var (status, response) = Result(await Signup(db).Submit(Request(signup), Ct));

        Assert.Equal(StatusCodes.Status400BadRequest, status);
        Assert.Null(response.Token);
        Assert.Equal(
            """{"practical":[{"type":"required","info":"practical fornavn","id":"fornavn"}]}""",
            response.Result.Errors.ToJsonString()
        );
        Assert.Empty(await db.SignupSubmissions.ToListAsync(Ct));
    }

    [Fact]
    public async Task NobodyCanSubmit_WhileTheSignupIsClosed()
    {
        // Agreed 2026-12-06; the previous system's submit worked whatever the dates
        using var db = await FormAsync(open: false);

        var (status, response) = Result(await Signup(db).Submit(Request(ValidSignup()), Ct));

        Assert.Equal(StatusCodes.Status403Forbidden, status);
        Assert.Null(response.Token);
        Assert.Equal("""{"confirm":[{"type":"signup_closed"}]}""", response.Result.Errors.ToJsonString());
        Assert.Empty(await db.SignupSubmissions.ToListAsync(Ct));
    }

    [Theory]
    [InlineData(false, "da")]
    [InlineData(true, "de")]
    [InlineData(true, null)]
    public async Task ASubmitWithoutTheSignupOrLanguage_IsABadRequest(bool withSignup, string? language)
    {
        using var db = await FormAsync();

        var result = await Signup(db).Submit(Request(withSignup ? ValidSignup() : null, language), Ct);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Empty(await db.SignupSubmissions.ToListAsync(Ct));
    }

    [Fact]
    public async Task Submit_HasItsOwnLimitPerAddress()
    {
        // S2: the previous system had no limit. The submits count apart from the reads.
        using var app = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("SignupClient:SubmitRequestsPerMinute", "2");
            builder.UseSetting("SignupClient:ReadRequestsPerMinute", "1");
        });
        using var client = app.CreateClient();

        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < 3; i++)
        {
            using var body = new StringContent("{}", Encoding.UTF8, "application/json");
            codes.Add((await client.PostAsync("/api/signup/submit", body, Ct)).StatusCode);
        }
        var read = await client.GetAsync("/api/signup/status", Ct);

        Assert.Equal([HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.TooManyRequests], codes);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
    }

    [Fact]
    public void ASubmit_MayBeAtMost256Kilobytes()
    {
        // Kestrel refuses a larger body with 413; the test server doesn't enforce body limits, so the limit is read
        var limit = typeof(SignupController)
            .GetMethod(nameof(SignupController.Submit))!
            .GetCustomAttributes(typeof(RequestSizeLimitAttribute), false)
            .Cast<RequestSizeLimitAttribute>()
            .Single();

        Assert.Equal(256 * 1024, SignupController.SubmitSizeLimit);
        Assert.Equal(SignupController.SubmitSizeLimit, ((IRequestSizeLimitMetadata)limit).MaxRequestBodySize);
    }
}
