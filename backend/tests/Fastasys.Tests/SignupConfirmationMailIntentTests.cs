using Fastasys.ApiService.Modules.Signup.Contracts;
using Fastasys.ApiService.Modules.Communications.Contracts;
using Fastasys.Modules.Signup.Submissions;
using SignupDbContext = Fastasys.Modules.Signup.Persistence.SignupDbContext;
using Fastasys.ApiService.Modules.Signup.Public;
using Fastasys.ApiService.Modules.Signup.Confirmation;
using Fastasys.ApiService.Modules.Signup.Evaluation;
using Fastasys.ApiService.Modules.Signup.Forms;
using Fastasys.ApiService.Modules.Wear.Contracts;
using System.Text.Json.Nodes;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Fastasys.Tests;

public sealed class SignupConfirmationMailIntentTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset Now = new(2027, 2, 15, 12, 0, 0, TimeSpan.Zero);

    private static readonly ConventionOptions Convention = new()
    {
        Start = new(2027, 3, 24),
        End = new(2027, 3, 29),
        SignupStart = new(2027, 2, 1),
        SignupEnd = new(2027, 2, 28),
    };

    private static readonly IOptions<SignupConfirmationMailOptions> Record = Options.Create(
        new SignupConfirmationMailOptions { RecordOutbox = true }
    );

    private static SignupController Signup(
        FastasysDbContext db,
        IOptions<SignupConfirmationMailOptions>? record = null
    ) =>
        SignupModuleTestServices.Create(db, Options.Create(Convention), new FixedClock(),
            new SignupPasswordGuard(Options.Create(new SignupClientOptions())), record);

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static async Task PrepareAsync(FastasysDbContext db)
    {
        if (db.Database.IsNpgsql())
            await db.Database.MigrateAsync(Ct);
        else
            await db.Database.EnsureCreatedAsync(Ct);

        (await db.SignupSettings.SingleAsync(Ct)).IsOpen = true;
        db.SignupConfigModules.Add(
            new SignupConfigModule { Key = "main", Definition = """{"age_kid":15,"age_young":21}""" }
        );
        db.SignupFormPages.Add(
            new SignupFormPage
            {
                Key = "practical",
                Definition = SignupFormJson.Serialize(
                    new SignupPageDefinition
                    {
                        Order = 1,
                        Sections =
                        [
                            new SignupSectionDefinition
                            {
                                Items =
                                [
                                    new() { FieldKey = "participant", Required = true },
                                    new() { FieldKey = "fornavn", Required = true },
                                    new() { FieldKey = "birthdate" },
                                    new() { FieldKey = "email" },
                                    new() { FieldKey = "main_lang" },
                                ],
                            },
                            new SignupSectionDefinition { Module = "pronouns" },
                        ],
                    }
                ),
            }
        );
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
    }

    private static async Task<string> SubmitAsync(
        SignupController signup,
        string language = "da",
        SignupInfoDto? info = null
    )
    {
        var request = new SignupSubmitRequestDto
        {
            Language = language,
            Info = info,
            Signup = JsonNode
                .Parse(
                    """
                    {"practical":{"participant":"Deltager","fornavn":"Test","birthdate":"1990-05-01",
                    "email":"test@example.invalid","main_lang":"da","pronouns":"ask"}}
                    """
                )!
                .AsObject(),
        };
        var response = await signup.Submit(request, Ct);
        Assert.True(
            response.Result is OkObjectResult,
            (response.Result as ObjectResult)?.Value is SignupSubmitResponseDto result
                ? result.Result.Errors.ToJsonString()
                : "Submit did not return 200"
        );
        var ok = Assert.IsType<OkObjectResult>(response.Result);
        return Assert.IsType<SignupSubmitResponseDto>(ok.Value).Token!;
    }

    [Fact]
    public async Task DefaultConfigurationDoesNotRecordMailIntent()
    {
        var options = new DbContextOptionsBuilder<FastasysDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var db = new FastasysDbContext(options);
        await PrepareAsync(db);
        var signup = Signup(db, Options.Create(new SignupConfirmationMailOptions()));
        var token = await SubmitAsync(signup);
        var response = await signup.Confirm(new() { Token = token }, Ct);

        Assert.IsType<OkObjectResult>(response.Result);
        Assert.Empty(await db.SignupConfirmationMailIntents.ToListAsync(Ct));
    }

    [PostgresFact]
    public async Task RecordsOneHeldIntentPerCommit_EvenWhenConfirmIsRetried()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        var options = database.Options;
        string token;
        await using (var db = new FastasysDbContext(options))
        {
            await PrepareAsync(db);
            token = await SubmitAsync(Signup(db, Record));
            Assert.Empty(await db.SignupConfirmationMailIntents.ToListAsync(Ct));
        }

        // Separate DbContexts and PostgreSQL connections, as real browser requests use.
        await using var first = new FastasysDbContext(options);
        await using var second = new FastasysDbContext(options);
        var results = await Task.WhenAll(
            Signup(first, Record).Confirm(new() { Token = token }, Ct),
            Signup(second, Record).Confirm(new() { Token = token }, Ct)
        );
        var success = Assert.Single(results, r => (r.Result as ObjectResult)?.StatusCode == StatusCodes.Status200OK);
        var conflicted = Assert.Single(results, r =>
            (r.Result as ObjectResult)?.StatusCode == StatusCodes.Status409Conflict
        );
        var info = Assert.IsType<SignupConfirmResponseDto>(((ObjectResult)success.Result!).Value).Info!;
        Assert.Contains(
            "already_confirmed",
            Assert
                .IsType<SignupConfirmResponseDto>(((ObjectResult)conflicted.Result!).Value)
                .Result.Errors.ToJsonString()
        );

        await using var dbAfter = new FastasysDbContext(options);
        var intent = await dbAfter.SignupConfirmationMailIntents.Include(row => row.SignupSubmission).SingleAsync(Ct);
        Assert.Equal(SignupConfirmationMailState.HeldForReview, intent.State);
        Assert.Equal(SignupConfirmationMailKind.NewSignup, intent.Kind);
        Assert.Equal(SignupConfirmationMail.StandardTemplate, intent.TemplateKey);
        Assert.Equal("da", intent.Language);
        Assert.Equal(intent.RecordedAt, intent.SignupSubmission.ConfirmedAt);
        Assert.Equal(info.Id, intent.SignupSubmission.ParticipantId);

        var edit = Signup(dbAfter, Record);
        token = await SubmitAsync(edit, "en", info);
        Assert.Single(await dbAfter.SignupConfirmationMailIntents.ToListAsync(Ct));
        var editResult = await edit.Confirm(new() { Token = token, Info = info }, Ct);
        Assert.IsType<OkObjectResult>(editResult.Result);
        var edited = await dbAfter.SignupConfirmationMailIntents.SingleAsync(
            row => row.Kind == SignupConfirmationMailKind.UpdatedSignup,
            Ct
        );
        Assert.Equal("en", edited.Language);
        Assert.Equal(2, await dbAfter.SignupConfirmationMailIntents.CountAsync(Ct));

        await using var owner = new SignupDbContext(database.SignupOptions);
        var dispatch = new SignupConfirmationDispatch(owner, new FixedClock());
        Assert.Null(await dispatch.ClaimAsync(Ct));
        Assert.False(await dispatch.ResendAsync(intent.SignupSubmissionId, true, Ct));

        // Deleting this test participant removes both submissions and their held confirmations.
        await dbAfter.Participants.Where(p => p.Id == info.Id).ExecuteDeleteAsync(Ct);
        Assert.Empty(await dbAfter.SignupConfirmationMailIntents.ToListAsync(Ct));
    }

    [PostgresFact]
    public async Task FailedOutboxInsertRollsBackSignupAndLeavesSubmissionUnconfirmed()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        var options = database.Options;
        string token;
        await using (var db = new FastasysDbContext(options))
        {
            await PrepareAsync(db);
            token = await SubmitAsync(Signup(db, Record));
            await db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE signup_confirmation_mail_intents ADD CONSTRAINT test_reject_intent CHECK (false)",
                Ct
            );
            await Assert.ThrowsAsync<DbUpdateException>(() => Signup(db, Record).Confirm(new() { Token = token }, Ct));
        }

        await using var verify = new FastasysDbContext(options);
        Assert.Empty(await verify.SignupConfirmationMailIntents.ToListAsync(Ct));
        Assert.Empty(await verify.Participants.ToListAsync(Ct));
        var submission = await verify.SignupSubmissions.SingleAsync(Ct);
        Assert.Null(submission.ConfirmedAt);
        Assert.Null(submission.ParticipantId);
    }

    [Theory]
    [InlineData(ParticipantCategory.JuniorId, null, false, "test@example.invalid")]
    [InlineData(ParticipantCategory.ParticipantId, TicketKind.Junior, false, "test@example.invalid")]
    [InlineData(ParticipantCategory.ParticipantId, TicketKind.JuniorReserve, false, "test@example.invalid")]
    [InlineData(ParticipantCategory.ParticipantId, null, true, "test@example.invalid")]
    [InlineData(ParticipantCategory.ParticipantId, null, false, "not an address")]
    [InlineData(ParticipantCategory.ParticipantId, null, false, "First Last <test@example.invalid>")]
    public void DoesNotRecordStandardMailForIneligibleSignups(
        int category,
        TicketKind? ticketKind,
        bool isAnnulled,
        string email
    )
    {
        var options = new DbContextOptionsBuilder<FastasysDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        using var db = new FastasysDbContext(options);
        var participant = new Participant
        {
            Id = 1,
            CategoryId = category,
            Email = email,
            IsAnnulled = isAnnulled,
        };
        var submission = new SignupSubmission
        {
            Id = 1,
            Language = "da",
            ConfirmedAt = Now.UtcDateTime,
        };
        var plan = new SignupEngine.Plan();
        if (ticketKind != null)
            plan.KeptTicketTypeIds.Add(1);
        var context = new SignupEngine.Context
        {
            Pages = new Dictionary<string, SignupPageDefinition>(),
            MainConfig = new JsonObject(),
            ChoiceCount = 0,
            OwnTickets = ticketKind is { } kind ? [new(1, 0, new DateOnly(2027, 3, 24), kind, true)] : [],
        };

        var intent = SignupConfirmationMail.Prepare(Record.Value, ParticipantModuleTestServices.Resolve<IEmailTemplateAvailability>(db), submission, participant, plan, context, false);

        Assert.Null(intent);
        Assert.Empty(db.ChangeTracker.Entries<SignupConfirmationMailIntent>());
    }
}
