using System.Security.Claims;
using System.Text.Json;
using Fastasys.ApiService.Modules.Communications.Notifications;
using Fastasys.ApiService.Modules.Communications.Templates;
using Fastasys.Modules.Communications.Persistence;
using Microsoft.Extensions.Configuration;
using Fastasys.ApiService.Modules.Signup.Confirmation;
using Fastasys.ApiService.Modules.Signup.Contracts;
using SignupDbContext = Fastasys.Modules.Signup.Persistence.SignupDbContext;
using Fastasys.Modules.Signup.Submissions;
using Fastasys.ApiService.Workflows.Signup;
using Fastasys.ApiService.Modules.Communications.Contracts;
using Fastasys.ApiService.Modules.Signup.Evaluation;
using Fastasys.ApiService.Modules.Signup.Review;
using Fastasys.ApiService.Modules.Payments.Hosted;
using Fastasys.Modules.Payments.Hosted;
using PaymentsDbContext = Fastasys.Modules.Payments.Persistence.PaymentsDbContext;
using Fastasys.ApiService.ReadProjections.Payments;
using Fastasys.ApiService.Modules.Activities.Schedules;
using Fastasys.ApiService.Modules.Signup.Settings;
using Fastasys.ApiService.Modules.Signup.Public;
using Fastasys.ApiService.ReadProjections.Signup;
using Fastasys.ApiService.Modules.Signup.Forms;
using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Lodging.Groups;
using Fastasys.ApiService.Modules.Lodging.Assignments;
using Fastasys.ApiService.Modules.Lodging.Planning;
using Fastasys.ApiService.Modules.Lodging.Contracts;
using Fastasys.ApiService.Modules.Wear.Contracts;
using System.Text.Json.Nodes;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Modules.Payments.Public;
using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Participants.Profile;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Services;
using Fastasys.Tests.testHelpers;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Fastasys.Tests;

// Pins api/signup/confirm, api/signup/load and an edit's api/signup/submit (the previous system SignupApiController
// confirmSignup/loadSignup), ported on 2026-12-07 as step 9d: one transaction (B1), a token confirmed once, the
// participant's password (6 digits, hashed, shown once, 10 wrong tries lock it for 15 minutes, a limit per address),
// what an edit keeps, and the load with warnings (B13).
public class SignupConfirmTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static readonly ConventionOptions Convention = new()
    {
        Start = new DateOnly(2027, 3, 24),
        End = new DateOnly(2027, 3, 29),
        SignupStart = new DateOnly(2027, 2, 1),
        SignupEnd = new DateOnly(2027, 2, 28),
        PayByDay = new DateOnly(2027, 3, 30),
    };

    private static readonly DateTimeOffset OnTime = new(2027, 2, 15, 12, 0, 0, TimeSpan.Zero);

    private const int Partout = 1;
    private const int DayTicket = 2;
    private const int StaffPartout = 3;
    private const int BankFee = 4;
    private const int Schedule = 10;

    private sealed class PaymentPreviewEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Fastasys.Tests";
        public string ContentRootPath { get; set; } = "/";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private readonly TestClock clock = new(OnTime);

    private SignupPasswordGuard guard = new(Options.Create(new SignupClientOptions()));

    private static SignupItemDefinition Item(string id, bool required = false) =>
        new() { FieldKey = id, Required = required };

    private static SignupPageDefinition Page(int order, string? module, params SignupItemDefinition[] items) =>
        new()
        {
            Order = order,
            Sections =
            [
                new SignupSectionDefinition { Items = items },
                .. module == null
                    ? Array.Empty<SignupSectionDefinition>()
                    : [new SignupSectionDefinition { Module = module }],
            ],
        };

    private static async Task<FastasysDbContext> FormAsync(DbContextOptions<FastasysDbContext>? options = null)
    {
        var db = new FastasysDbContext(
            options ?? new DbContextOptionsBuilder<FastasysDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options
        );
        if (db.Database.IsNpgsql())
            await db.Database.MigrateAsync(Ct);
        else
            await db.Database.EnsureCreatedAsync(Ct);
        (await db.SignupSettings.SingleAsync(Ct)).IsOpen = true;
        db.SignupConfigModules.AddRange(
            new SignupConfigModule
            {
                Key = "main",
                Definition = """{"age_kid":15,"age_young":21,"main_signup_only":{"pages":["activity"]}}""",
            },
            new SignupConfigModule
            {
                Key = "activities",
                Definition = """{"choices":{"prio":{"da":["1","2","3","4"],"en":["1","2","3","4"]}}}""",
            }
        );
        db.SignupFormPages.AddRange(
            Form(
                "practical",
                Page(
                    1,
                    "pronouns",
                    Item("participant", required: true),
                    Item("fornavn", required: true),
                    Item("birthdate"),
                    Item("email"),
                    Item("gdpr_accept")
                )
            ),
            Form("entry", Page(2, null, Item("entry:partout"), Item("entry:1"))),
            Form("activity", Page(3, "activities", Item("activity_language:dansk"), Item("activity_language:engelsk"))),
            Form("together", Page(4, "hero"))
        );
        // The participant categories, countries and hero task categories are the seeded ones
        db.TicketTypes.AddRange(
            Ticket(Partout, "Indgang - Partout", 400, TicketKind.Entrance, partout: true),
            Ticket(DayTicket, "Indgang - Enkelt", 120, TicketKind.Entrance, partout: false),
            Ticket(StaffPartout, "GRATIST Partout", 0, TicketKind.Entrance, partout: true, offered: false),
            Ticket(BankFee, "Bankoverførselsgebyr", 20, TicketKind.BankFee, partout: false)
        );
        db.Activities.Add(
            new Activity
            {
                Id = 1,
                Title = "Scenarie",
                Type = ActivityType.Scenario,
                GameMastersPerTeam = 1,
                MaxPlayersPerTeam = 5,
                Price = 30,
            }
        );
        db.Schedules.Add(
            new Schedule
            {
                Id = Schedule,
                ActivityId = 1,
                StartTime = new DateTime(2027, 3, 25, 10, 0, 0, DateTimeKind.Utc),
                EndTime = new DateTime(2027, 3, 25, 14, 0, 0, DateTimeKind.Utc),
            }
        );
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        return db;
    }

    private static SignupFormPage Form(string key, SignupPageDefinition page) =>
        new() { Key = key, Definition = SignupFormJson.Serialize(page) };

    private static TicketType Ticket(
        int id,
        string name,
        int price,
        TicketKind kind,
        bool partout,
        bool offered = true
    ) =>
        new()
        {
            Id = id,
            Name = name,
            Price = price,
            Day = Convention.Start!.Value,
            Kind = kind,
            IsAllConvention = partout,
            IsOfferedInSignup = offered,
        };

    private SignupController Signup(FastasysDbContext db, SignupQuoteAccess? quoteAccess = null) =>
        SignupModuleTestServices.Create(db, Options.Create(Convention), clock, guard, quoteAccess: quoteAccess);

    private static JsonObject NewSignup() =>
        JsonNode
            .Parse(
                """
                {
                  "practical": {
                    "participant": "Deltager", "fornavn": "Test", "birthdate": "1990-05-01",
                    "email": "test@example.invalid", "gdpr_accept": "on", "pronouns": "ask"
                  },
                  "entry": { "entry:partout": "on" },
                  "activity": { "activity_language:dansk": "on", "activity:10": "1" },
                  "together": { "hero:2027-03-25-morning": "on" }
                }
                """
            )!
            .AsObject();

    private static (int Status, T Value) Result<T>(ActionResult<T> result)
    {
        var objectResult = Assert.IsAssignableFrom<ObjectResult>(result.Result);
        return (objectResult.StatusCode ?? 200, Assert.IsAssignableFrom<T>(objectResult.Value));
    }

    private async Task<string> SubmitAsync(FastasysDbContext db, JsonObject signup, SignupInfoDto? info = null)
    {
        var (status, response) = Result(
            await Signup(db)
                .Submit(
                    new SignupSubmitRequestDto
                    {
                        Signup = signup,
                        Language = "da",
                        Info = info,
                    },
                    Ct
                )
        );
        Assert.True(status == 200, response.Result.Errors.ToJsonString());
        return response.Token!;
    }

    private async Task<(int Status, SignupConfirmResponseDto Response)> ConfirmAsync(
        FastasysDbContext db,
        string token,
        SignupInfoDto? info = null
    ) => Result(await Signup(db).Confirm(new SignupConfirmRequestDto { Token = token, Info = info }, Ct));

    private async Task<(int Status, SignupLoadResponseDto Response)> LoadAsync(
        FastasysDbContext db,
        string id,
        string password
    ) => Result(await Signup(db).Load(new SignupLoadRequestDto { Id = id, Password = password }, Ct));

    private static string ErrorType(JsonObject errors) => (string)errors["confirm"]![0]!["type"]!;

    // A participant who signed up before, with the given password
    private static async Task<Participant> ExistingAsync(FastasysDbContext db, int id, string password = "123456")
    {
        var participant = new Participant
        {
            Id = id,
            FirstName = "Før",
            Email = $"p{id}@example.invalid",
            BirthDate = new DateOnly(1990, 5, 1),
            Pronouns = "ask",
            PasswordHash = TestHelper.GetSeedPasswordHash(password),
            AmountPaid = 100,
        };
        db.Participants.Add(participant);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        return participant;
    }

    private static SignupInfoDto Info(int id, string password = "123456") => new() { Id = id, Password = password };

    [Fact]
    public async Task ConfirmedSignupOnlyIssuesPaymentLinkForExplicitDevelopmentPreview()
    {
        using var db = await FormAsync();
        var token = await SubmitAsync(db, NewSignup());
        var links = new PublicPaymentLinks(
            new EphemeralDataProtectionProvider(),
            clock,
            Options.Create(new PublicPaymentLinkOptions { EnableDevelopmentPreview = true }),
            new PaymentPreviewEnvironment()
        );
        var controller = SignupModuleTestServices.Create(db, Options.Create(Convention), clock, guard, paymentLinks: links);
        var (status, response) = Result(await controller.Confirm(new SignupConfirmRequestDto { Token = token }, Ct));
        Assert.Equal(200, status);
        Assert.NotNull(response.PaymentLink);
        Assert.StartsWith("/payment#token=", response.PaymentLink);
        var capability = links.Read(response.PaymentLink["/payment#token=".Length..]);
        Assert.NotNull(capability);
        Assert.Equal(response.Info!.Id, capability.ParticipantId);

        var preview = await new PublicPaymentsController(new ParticipantCheckoutFacts(db,
            ParticipantModuleTestServices.Resolve<IPaymentPriceFacts>(db),
            ParticipantModuleTestServices.Resolve<IParticipantTicketFacts>(db), clock), links).Preview(
            new PublicPaymentRequest(response.PaymentLink["/payment#token=".Length..]), Ct);
        var payment = Assert.IsType<PublicPaymentPreview>(Assert.IsType<OkObjectResult>(preview.Result).Value);
        Assert.Equal(430, payment.Amount);
        Assert.False(payment.CanPay);
        Assert.Empty(await db.Payments.ToListAsync(Ct));

        var rejected = Result(await controller.Confirm(new SignupConfirmRequestDto { Token = token }, Ct));
        Assert.Equal(409, rejected.Status);
        Assert.Null(rejected.Value.PaymentLink);
    }

    [PostgresFact]
    public async Task StaffPreviewUsesServerPriceWhileClosedAndCreatesNoParticipantSubmissionMailOrPayment()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await FormAsync(database.Options);
        var settings = await db.SignupSettings.SingleAsync(Ct);
        settings.IsOpen = false;
        await db.SaveChangesAsync(Ct);
        var dates = Options.Create(Convention);
        var status = new SignupStatusReader(db, dates, clock);
        Assert.False((await status.ReadAsync(Ct)).IsSignupOpen);
        var evaluation = ParticipantModuleTestServices.Resolve<SignupEvaluation>(db, dates);
        var controller = new StaffSignupReviewController(evaluation, status, clock);
        var response = await controller.Review(new(NewSignup(), "da"), Ct);
        var result = Assert.IsType<SignupSubmitResultDto>(Assert.IsType<OkObjectResult>(response.Result).Value);
        Assert.Empty(result.Errors);
        Assert.Equal(430, result.Total);
        Assert.Empty(await db.Participants.AsNoTracking().ToListAsync(Ct));
        Assert.Empty(await db.SignupSubmissions.AsNoTracking().ToListAsync(Ct));
        Assert.Empty(await db.SignupConfirmationMailIntents.AsNoTracking().ToListAsync(Ct));
        Assert.Empty(await db.Payments.AsNoTracking().ToListAsync(Ct));
        await using var owner = new PaymentsDbContext(database.PaymentsOptions);
        Assert.Empty(await owner.CheckoutJobs.AsNoTracking().ToListAsync(Ct));
    }

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StaffPreviewTestMailUsesCurrentTemplateAndOwnAddressWithoutPersistingSignup(bool delivered)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await FormAsync(database.Options);
        var staff = new User { Username = "synthetic-staff", Email = "staff@example.invalid", IsActive = true };
        db.Users.Add(staff);
        await db.SaveChangesAsync(Ct);

        await using var communications = new CommunicationsDbContext(database.CommunicationsOptions);
        var editor = new EmailTemplateEditor(communications);
        var existing = (await editor.GetAsync("signup-confirmation", "da", Ct)).Value!;
        Assert.Equal(EmailTemplateStatus.Success, (await editor.UpdateAsync("signup-confirmation", "da",
            new("Fiktiv skabelon", existing.Body, existing.Revision), Ct)).Status);
        var transport = new PreviewTransport(delivered);
        var sender = new TemplateMailSender(transport, editor, NullLogger<TemplateMailSender>.Instance);
        using var attempts = new StaffPreviewMailAttempts();
        var dates = Options.Create(Convention);
        var reader = new SignupStatusReader(db, dates, clock);
        var evaluation = ParticipantModuleTestServices.Resolve<SignupEvaluation>(db, dates);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["TemplateMail:LoginUrl"] = "https://fastasys.example.invalid/login",
            ["TemplateMail:From"] = "sender@example.invalid",
        }).Build();
        // Real signup dispatch is disabled. Preview mail is a separate, explicit staff-only action.
        var controller = new StaffSignupPreviewMailController(db, evaluation, reader, new SignupRegistrationSummary(db),
            sender, attempts, Options.Create(new SignupConfirmationMailOptions()), config, clock)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, staff.Id.ToString())], "test")),
                },
            },
        };

        var draft = NewSignup();
        var attempt = new StaffSignupPreviewMailRequest(draft, "da", 430, Guid.NewGuid());
        var changed = Assert.IsType<ConflictObjectResult>(await controller.Send(attempt with { ReviewedTotal = 1 }, Ct));
        Assert.Equal("reviewChanged", JsonSerializer.SerializeToElement(changed.Value).GetProperty("reason").GetString());
        Assert.Equal(0, transport.Calls);

        var response = Assert.IsType<OkObjectResult>(await controller.Send(attempt, Ct));
        Assert.Equal(delivered ? "sent" : "uncertain", JsonSerializer.SerializeToElement(response.Value).GetProperty("status").GetString());
        Assert.Equal(1, transport.Calls);
        Assert.Equal("staff@example.invalid", transport.Recipient);
        Assert.Equal("[TEST] Fiktiv skabelon", transport.Subject);
        Assert.Contains("TESTMAIL", transport.Body);
        Assert.Contains("Indgang - Partout", transport.Body);
        Assert.Contains("Scenarie", transport.Body);
        Assert.Contains("430,00 kr.", transport.Body);
        Assert.Contains("28 februar 2027", transport.Body);
        Assert.DoesNotContain("29 marts 2027", transport.Body);
        Assert.Contains("https://fastasys.example.invalid/management/signup-preview", transport.Body);
        Assert.DoesNotContain("test@example.invalid", transport.Body);
        Assert.DoesNotContain("#token=", transport.Body);

        // No retries (including a fresh request while cooldown applies), even when SMTP was uncertain.
        Assert.Equal(429, Assert.IsType<ObjectResult>(await controller.Send(attempt, Ct)).StatusCode);
        Assert.Equal(429, Assert.IsType<ObjectResult>(await controller.Send(attempt with { AttemptId = Guid.NewGuid() }, Ct)).StatusCode);
        Assert.Equal(1, transport.Calls);
        Assert.Empty(await db.Participants.AsNoTracking().ToListAsync(Ct));
        Assert.Empty(await db.SignupSubmissions.AsNoTracking().ToListAsync(Ct));
        Assert.Empty(await db.SignupConfirmationMailIntents.AsNoTracking().ToListAsync(Ct));
        Assert.Empty(await db.Payments.AsNoTracking().ToListAsync(Ct));
        await using var owner = new PaymentsDbContext(database.PaymentsOptions);
        Assert.Empty(await owner.CheckoutJobs.AsNoTracking().ToListAsync(Ct));

        staff.Email = "invalid";
        await db.SaveChangesAsync(Ct);
        var invalidAddress = Assert.IsType<BadRequestObjectResult>(await controller.Send(attempt with { AttemptId = Guid.NewGuid() }, Ct));
        Assert.Equal("invalidStaffEmail", JsonSerializer.SerializeToElement(invalidAddress.Value).GetProperty("reason").GetString());
        staff.IsActive = false;
        await db.SaveChangesAsync(Ct);
        Assert.IsType<ForbidResult>(await controller.Send(attempt with { AttemptId = Guid.NewGuid() }, Ct));
        Assert.Equal(1, transport.Calls);
    }

    private sealed class PreviewTransport(bool delivered) : IImmediateMailTransport
    {
        public bool IsConfigured => true;
        public int Calls { get; private set; }
        public string Recipient { get; private set; } = "";
        public string Subject { get; private set; } = "";
        public string Body { get; private set; } = "";
        public Task<bool> SendAsync(string recipient, string subject, string body, CancellationToken ct)
        {
            Calls++;
            Recipient = recipient;
            Subject = subject;
            Body = body;
            return Task.FromResult(delivered);
        }
    }

    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HostedCheckoutJobCommitsWithConfirmationOrRollsBackTogether(bool rejectQueue)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await FormAsync(database.Options);
        var token = await SubmitAsync(db, NewSignup());
        await using var owner = new PaymentsDbContext(database.PaymentsOptions);
        var queue = new ParticipantCheckoutQueue(owner, clock, new EnabledCheckoutStub());
        var links = new PublicPaymentLinks(new EphemeralDataProtectionProvider(), clock,
            Options.Create(new PublicPaymentLinkOptions { EnableHostedParticipantLinks = true, IsolatedTestDatabaseConfirmed = true }),
            new PaymentPreviewEnvironment());
        var controller = SignupModuleTestServices.Create(db, Options.Create(Convention), clock, guard,
            paymentLinks: links, checkoutQueue: queue);

        if (rejectQueue)
        {
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE payment_checkout_jobs ADD CONSTRAINT force_queue_failure CHECK (false)", Ct);
            await Assert.ThrowsAsync<Npgsql.PostgresException>(() => controller.Confirm(new() { Token = token }, Ct));
        }
        else
        {
            var (status, response) = Result(await controller.Confirm(new SignupConfirmRequestDto { Token = token }, Ct));
            Assert.Equal(200, status);
            Assert.NotNull(response.PaymentLink);
            Assert.True(links.Read(response.PaymentLink["/payment#token=".Length..])!.Hosted);
        }

        await using var verify = new FastasysDbContext(database.Options);
        var submission = await verify.SignupSubmissions.AsNoTracking().SingleAsync(Ct);
        if (rejectQueue)
        {
            Assert.Null(submission.ConfirmedAt);
            Assert.Empty(await verify.Participants.AsNoTracking().ToListAsync(Ct));
            Assert.Empty(await owner.CheckoutJobs.AsNoTracking().ToListAsync(Ct));
        }
        else
        {
            Assert.NotNull(submission.ConfirmedAt);
            var job = await owner.CheckoutJobs.AsNoTracking().SingleAsync(Ct);
            Assert.Equal(submission.Id, job.SubmissionId);
            Assert.Equal(submission.ParticipantId, job.ParticipantId);
            Assert.Equal(ParticipantCheckoutState.Queued, job.State);
            Assert.Empty(await verify.Payments.AsNoTracking().ToListAsync(Ct));
        }
    }

    [PostgresTheory]
    [InlineData(true, false, "Deltager")]
    [InlineData(false, false, "Deltager")]
    [InlineData(true, true, "Deltager")]
    [InlineData(true, false, "Arrangør")]
    [InlineData(true, false, "Forælder")]
    [InlineData(true, false, "Barn")]
    [InlineData(true, false, "Ung")]
    public async Task ConfirmationEmailIsQueuedAndSendsOnlyToTheCapturedCurrentRecipientOnce(bool deliverySucceeds, bool changeRecipient, string category)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await FormAsync(database.Options);
        var draft = NewSignup();
        if (category != "Deltager")
        {
            var seeded = SignupFormSeed.ReadResources("pages").Single(page => page.Key == "practical");
            var choice = SignupFormJson.ParsePage(SignupFormSeed.PageFromSeed(seeded.Key, seeded.Json))
                .Sections!.SelectMany(section => section.Items ?? []).Single(item => item.FieldKey == "participant");
            (await db.SignupFormPages.SingleAsync(page => page.Key == "practical", Ct)).Definition = SignupFormJson.Serialize(
                Page(1, "pronouns", choice, Item("fornavn", required: true), Item("birthdate"), Item("email"),
                    Item("gdpr_accept"), Item("misc:alea"), Item("work_area")));
            draft["practical"]!["participant"] = category is "Barn" or "Ung" ? "Deltager" : category;
            draft.Remove("activity");
            draft.Remove("together");
            if (category == "Arrangør")
            {
                var organizer = Ticket(5, "Synthetic organiser entrance", 225, TicketKind.Entrance, partout: true);
                organizer.IsForOrganizers = true;
                organizer.IsForAleaMembers = true;
                db.TicketTypes.AddRange(organizer, Ticket(6, "Synthetic Alea membership", 100, TicketKind.AleaMembership, partout: true));
                db.OrganizerAreas.Add(new OrganizerArea { Id = 100, NameDanish = "Synthetic organiser area" });
                draft["practical"]!["work_area"] = "100";
                draft["practical"]!["misc:alea"] = "on";
            }
            else if (category == "Forælder")
            {
                db.TicketTypes.Add(Ticket(5, "Synthetic Junior parent entrance", 25, TicketKind.Parent, partout: true));
                draft.Remove("entry");
            }
            else
            {
                var child = category == "Barn";
                var entrance = Ticket(5, child ? "Synthetic child entrance" : "Synthetic youth entrance", child ? 0 : 350,
                    TicketKind.Entrance, partout: true);
                entrance.AgeGroup = child ? TicketAgeGroup.Child : TicketAgeGroup.Young;
                db.TicketTypes.Add(entrance);
                draft["practical"]!["birthdate"] = child ? "2014-11-09" : "2009-11-09";
                if (child)
                {
                    var family = Ticket(6, "Synthetic free FastaFamily", 0, TicketKind.Sleeping, partout: true);
                    family.AgeGroup = TicketAgeGroup.Child;
                    family.IsFastaFamily = true;
                    db.TicketTypes.Add(family);
                    (await db.SignupFormPages.SingleAsync(page => page.Key == "entry", Ct)).Definition = SignupFormJson.Serialize(
                        Page(2, null, Item("entry:partout"), Item("sleeping:partout"), Item("sleeping_area:family")));
                    draft["entry"]!["sleeping:partout"] = "on";
                    draft["entry"]!["sleeping_area:family"] = "on";
                }
            }
            await db.SaveChangesAsync(Ct);
        }
        var token = await SubmitAsync(db, draft);
        await using var checkoutOwner = new PaymentsDbContext(database.PaymentsOptions);
        var queue = new ParticipantCheckoutQueue(checkoutOwner, clock, new EnabledCheckoutStub());
        var keys = new EphemeralDataProtectionProvider();
        var environment = new PaymentPreviewEnvironment { EnvironmentName = Environments.Production };
        var delivery = Options.Create(new SignupConfirmationMailOptions
        {
            DispatchEnabled = true,
            ProductionApproved = true,
            PublicBaseUrl = "https://fastasys.example.invalid",
            RegistrationUrl = "https://festival.example.invalid/signup",
            ContactEmail = "info@example.invalid",
        });
        var links = new PublicPaymentLinks(keys, clock, Options.Create(new PublicPaymentLinkOptions()),
            environment, Options.Create(new ParticipantCheckoutOptions { Enabled = true, ProductionApproved = true }));
        var capture = new SignupConfirmationCapture(new SignupRegistrationSummary(db), keys, delivery, environment);
        var controller = SignupModuleTestServices.Create(db, Options.Create(Convention), clock, guard,
            record: delivery, paymentLinks: links, checkoutQueue: queue, capture: capture);

        var (status, response) = Result(await controller.Confirm(new SignupConfirmRequestDto { Token = token }, Ct));
        Assert.Equal(200, status);
        Assert.True(response.ConfirmationQueued);
        Assert.Equal(category switch { "Arrangør" => 325, "Forælder" => 25, "Barn" => 0, "Ung" => 350, _ => 430 }, response.Result.Total);
        await using var signupOwner = new SignupDbContext(database.SignupOptions);
        var intent = await signupOwner.MailIntents.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(SignupConfirmationMailState.Queued, intent.State);
        Assert.NotNull(intent.ProtectedSnapshot);
        Assert.DoesNotContain("test@example.invalid", intent.ProtectedSnapshot);
        Assert.DoesNotContain(response.Info!.Password!, intent.ProtectedSnapshot);
        Assert.Equal(category == "Barn" ? 0 : 1, await checkoutOwner.CheckoutJobs.AsNoTracking().CountAsync(Ct));

        if (changeRecipient)
        {
            var participant = await db.Participants.SingleAsync(Ct);
            participant.Email = "replacement@example.invalid";
            await db.SaveChangesAsync(Ct);
        }

        var transport = new ScriptedSignupMail(deliverySucceeds);
        var facts = new ParticipantCheckoutFacts(db, ParticipantModuleTestServices.Resolve<IPaymentPriceFacts>(db),
            ParticipantModuleTestServices.Resolve<IParticipantTicketFacts>(db), clock);
        var dispatch = new SignupConfirmationDispatch(signupOwner, clock);
        var worker = new SignupConfirmationProcessor(dispatch, transport, links, queue, facts, db, keys, delivery, environment,
            NullLogger<SignupConfirmationProcessor>.Instance);

        Assert.True(await worker.ProcessOneAsync(Ct));
        Assert.False(await worker.ProcessOneAsync(Ct)); // Never repeat automatically, even after an uncertain SMTP result.
        var saved = await dispatch.ReadStatusAsync(intent.SignupSubmissionId, Ct);
        Assert.Equal(changeRecipient ? SignupConfirmationMailState.Superseded
            : deliverySucceeds ? SignupConfirmationMailState.Sent : SignupConfirmationMailState.ReviewRequired, saved!.State);
        Assert.Equal(changeRecipient ? 0 : 1, transport.Calls);
        if (!changeRecipient)
        {
            Assert.Equal("test@example.invalid", transport.Recipient);
            Assert.Contains(category switch
            {
                "Arrangør" => "Synthetic organiser entrance",
                "Forælder" => "Synthetic Junior parent entrance",
                "Barn" => "Synthetic child entrance",
                "Ung" => "Synthetic youth entrance",
                _ => "Indgang - Partout",
            }, transport.Values!["registrationSummary"]);
            if (category == "Arrangør") Assert.Contains("Synthetic Alea membership", transport.Values["registrationSummary"]);
            if (category == "Deltager")
            {
                Assert.Contains("Scenarie", transport.Values["registrationSummary"]);
                Assert.Contains("Heltestyrken", transport.Values["registrationSummary"]);
            }
            if (category == "Barn")
            {
                Assert.DoesNotContain("#token=", transport.Values["paymentDetails"]);
                Assert.Contains("Der er intet restbeløb.", transport.Values["paymentDetails"]);
                Assert.Contains("Synthetic free FastaFamily", transport.Values["registrationSummary"]);
            }
            else Assert.Contains("https://fastasys.example.invalid/payment#token=", transport.Values["paymentDetails"]);
            Assert.DoesNotContain(response.Info.Password!, transport.Values["registrationSummary"]);
            Assert.DoesNotContain("foreninglet.dk", transport.Values["paymentDetails"]);
            Assert.Equal("28 februar 2027", transport.Values["changeDeadline"]);
            Assert.Empty(await db.Payments.AsNoTracking().ToListAsync(Ct));
            if (deliverySucceeds)
            {
                Assert.True(await dispatch.ResendAsync(intent.SignupSubmissionId, false, Ct));
                Assert.False(await dispatch.ResendAsync(intent.SignupSubmissionId, false, Ct));
            }
            else Assert.False(await dispatch.ResendAsync(intent.SignupSubmissionId, false, Ct));
        }
    }

    [PostgresTheory]
    [InlineData(false, "da", "none")]
    [InlineData(false, "da", "plus")]
    [InlineData(true, "da", "none")]
    [InlineData(false, "en", "none")]
    [InlineData(true, "en", "none")]
    [InlineData(false, "da", "recipient")]
    [InlineData(true, "en", "status")]
    [InlineData(false, "en", "submission")]
    [InlineData(false, "da", "template")]
    [InlineData(true, "da", "template")]
    public async Task JuniorConfirmationSendsTheCorrectRenderedTemplateOnlyToSignupEmail(bool reserve, string language, string changed)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await FormAsync(database.Options);
        var plus = changed == "plus";
        if (plus) changed = "none";
        await ConfigureJuniorFormAsync(db, reserve ? 60 : 0);
        var draft = JuniorDraft("Test junior");
        if (plus)
        {
            (await db.SignupFormPages.SingleAsync(page => page.Key == "junior", Ct)).Definition = SignupFormJson.Serialize(
                Page(2, null, Item("junior:entrance"), Item("junior:plus"), Item("junior:contact_name"), Item("junior:contact_number"), Item("junior:contact_mail")));
            db.SignupFormPages.Add(Form("entry", Page(3, null, Item("entry:1"))));
            draft["junior"]!["junior:plus"] = "on";
            draft["entry"] = new JsonObject { ["entry:1"] = "on" };
            await db.SaveChangesAsync(Ct);
        }
        var submitted = Result(await Signup(db).Submit(new SignupSubmitRequestDto { Signup = draft, Language = language }, Ct));
        Assert.Equal(200, submitted.Status);
        Assert.Equal(reserve ? 0 : plus ? 370 : 250, submitted.Value.Result.Total);
        await using var checkoutOwner = new PaymentsDbContext(database.PaymentsOptions);
        var queue = new ParticipantCheckoutQueue(checkoutOwner, clock, new EnabledCheckoutStub());
        var keys = new EphemeralDataProtectionProvider();
        var environment = new PaymentPreviewEnvironment { EnvironmentName = Environments.Production };
        var delivery = Options.Create(new SignupConfirmationMailOptions
        {
            DispatchEnabled = true,
            ProductionApproved = true,
            PublicBaseUrl = "https://fastasys.example.invalid",
            RegistrationUrl = "https://festival.example.invalid/signup",
            ContactEmail = "info@example.invalid",
        });
        var links = new PublicPaymentLinks(keys, clock, Options.Create(new PublicPaymentLinkOptions()), environment,
            Options.Create(new ParticipantCheckoutOptions { Enabled = true, ProductionApproved = true }));
        var capture = new SignupConfirmationCapture(new SignupRegistrationSummary(db), keys, delivery, environment);
        var controller = SignupModuleTestServices.Create(db, Options.Create(Convention), clock, guard,
            record: delivery, paymentLinks: links, checkoutQueue: queue, capture: capture);
        var (status, response) = Result(await controller.Confirm(new SignupConfirmRequestDto { Token = submitted.Value.Token }, Ct));
        Assert.Equal(200, status);
        Assert.True(response.ConfirmationQueued);
        Assert.Equal(!reserve, response.PaymentLink is not null);
        await using var signupOwner = new SignupDbContext(database.SignupOptions);
        var intent = await signupOwner.MailIntents.AsNoTracking().SingleAsync(Ct);
        var template = reserve ? SignupConfirmationMail.ReserveTemplate : SignupConfirmationMail.JuniorTemplate;
        Assert.Equal(template, intent.TemplateKey);
        Assert.Equal(language, intent.Language);
        Assert.NotNull(intent.ProtectedSnapshot);
        Assert.DoesNotContain("guardian@example.invalid", intent.ProtectedSnapshot);
        Assert.DoesNotContain("Testjunior@example.invalid", intent.ProtectedSnapshot);
        var snapshot = JsonSerializer.Deserialize<SignupConfirmationSnapshot>(SignupConfirmationCapture.Protector(keys, intent.SignupSubmissionId).Unprotect(intent.ProtectedSnapshot));
        Assert.NotNull(snapshot);
        Assert.Equal("Testjunior@example.invalid", snapshot.Recipient);
        Assert.DoesNotContain("guardian@example.invalid", snapshot.Summary);
        Assert.DoesNotContain("Synthetic guardian", snapshot.Summary);
        Assert.DoesNotContain("+4512345678", snapshot.Summary);
        Assert.DoesNotContain(response.Info!.Password!, snapshot.Summary);
        var participant = await db.Participants.SingleAsync(p => p.Id == response.Info.Id, Ct);
        if (changed == "recipient") participant.Email = "new@example.invalid";
        if (changed == "status") (await db.TicketTypes.SingleAsync(t => t.Kind == TicketKind.JuniorReserve, Ct)).Kind = TicketKind.Junior;
        if (changed == "submission") db.SignupSubmissions.Add(new SignupSubmission
        {
            Token = new string('f', SignupSubmission.TokenLength),
            ParticipantId = participant.Id,
            Language = language,
            CreatedAt = OnTime.UtcDateTime.AddSeconds(1),
            ConfirmedAt = OnTime.UtcDateTime.AddSeconds(1),
        });
        // A reserve may have other charges; never disclose a payment demand in the waitlist mail.
        if (reserve) db.ParticipantTickets.Add(new ParticipantTicket
        {
            ParticipantId = participant.Id,
            TicketType = Ticket(99, "Synthetic extra", 75, TicketKind.Other, partout: true),
        });
        await db.SaveChangesAsync(Ct);
        await using var communications = new CommunicationsDbContext(database.CommunicationsOptions);
        var editor = new EmailTemplateEditor(communications);
        if (reserve && changed == "none")
        {
            var defaults = (await editor.GetAsync(template, language, Ct)).Value!;
            Assert.Equal(EmailTemplateStatus.Success, (await editor.UpdateAsync(template, language,
                new(defaults.Subject, defaults.Body + "\nDeadline: {{changeDeadline}}", defaults.Revision), Ct)).Status);
        }
        if (changed == "template")
        {
            // A historical administrator override cannot omit the new mandatory safety content.
            communications.EmailTemplateOverrides.Add(new EmailTemplateOverride
            {
                Key = template,
                Language = language,
                Revision = 7,
                Subject = "Edited historical Junior template",
                Body = "Hello {{firstName}}. {{juniorContact}}. {{registrationSummary}}. {{participantId}}. {{registrationLink}}.",
            });
            await communications.SaveChangesAsync(Ct);
        }
        var transport = new PreviewTransport(true);
        var sender = new TemplateMailSender(transport, editor, NullLogger<TemplateMailSender>.Instance);
        var facts = new ParticipantCheckoutFacts(db, ParticipantModuleTestServices.Resolve<IPaymentPriceFacts>(db),
            ParticipantModuleTestServices.Resolve<IParticipantTicketFacts>(db), clock);
        var dispatch = new SignupConfirmationDispatch(signupOwner, clock);
        var worker = new SignupConfirmationProcessor(dispatch, sender, links, queue, facts, db, keys, delivery, environment,
            NullLogger<SignupConfirmationProcessor>.Instance);
        Assert.True(await worker.ProcessOneAsync(Ct));
        Assert.False(await worker.ProcessOneAsync(Ct));
        var saved = await dispatch.ReadStatusAsync(intent.SignupSubmissionId, Ct);
        Assert.Equal(changed == "none" ? SignupConfirmationMailState.Sent : changed == "template"
            ? SignupConfirmationMailState.ReviewRequired : SignupConfirmationMailState.Superseded, saved!.State);
        Assert.Equal(changed == "none" ? 1 : 0, transport.Calls);
        if (changed == "template")
        {
            Assert.Equal("templateNeedsReview", saved.Reason);
            Assert.Equal(7, (await editor.GetAsync(template, language, Ct)).Value!.Revision);
        }
        if (changed == "none")
        {
            Assert.Equal("Testjunior@example.invalid", transport.Recipient);
            Assert.DoesNotContain("guardian@example.invalid", transport.Body);
            Assert.DoesNotContain("Synthetic guardian", transport.Body);
            Assert.DoesNotContain("+4512345678", transport.Body);
            Assert.DoesNotContain(response.Info.Password!, transport.Body);
            Assert.DoesNotContain("{{", transport.Body);
            Assert.Contains("https://festival.example.invalid/signup", transport.Body);
            if (reserve)
            {
                Assert.Contains(language == "da" ? "ikke endeligt tilmeldt" : "not finally registered", transport.Body);
                Assert.Contains(language == "da" ? "Du skal ikke betale noget nu" : "Do not pay anything now", transport.Body);
                Assert.DoesNotContain("#token=", transport.Body);
                Assert.DoesNotContain("DKK", transport.Body);
                Assert.DoesNotContain("kr.", transport.Body);
                Assert.Contains(language == "da" ? "28 februar 2027" : "28 February 2027", transport.Body);
            }
            else
            {
                Assert.Contains(language == "da" ? "reserveret en plads" : "a place is held", transport.Body);
                Assert.Contains("https://fastasys.example.invalid/payment#token=", transport.Body);
                Assert.Contains(plus ? "370,00 kr." : language == "da" ? "250,00 kr." : "DKK 250.00", transport.Body);
                if (plus) Assert.Contains("Indgang - Enkelt", transport.Body);
            }
            Assert.True(await dispatch.ResendAsync(intent.SignupSubmissionId, false, Ct));
            Assert.False(await dispatch.ResendAsync(intent.SignupSubmissionId, false, Ct));
            Assert.True(await worker.ProcessOneAsync(Ct));
            Assert.False(await worker.ProcessOneAsync(Ct));
            Assert.Equal(2, transport.Calls);
        }
        Assert.Equal(reserve ? 0 : 1, await checkoutOwner.CheckoutJobs.AsNoTracking().CountAsync(Ct));
        Assert.Empty(await db.Payments.AsNoTracking().ToListAsync(Ct));
    }

    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StaffPreviewUsesJuniorTemplateAndOnlyTheAuthenticatedStaffAddress(bool reserve)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await FormAsync(database.Options);
        await ConfigureJuniorFormAsync(db, reserve ? 60 : 0);
        var staff = new User { Username = "synthetic-staff", Email = "staff@example.invalid", IsActive = true };
        db.Users.Add(staff);
        await db.SaveChangesAsync(Ct);
        var count = await db.Participants.CountAsync(Ct);
        await using var communications = new CommunicationsDbContext(database.CommunicationsOptions);
        var editor = new EmailTemplateEditor(communications);
        var transport = new PreviewTransport(true);
        var sender = new TemplateMailSender(transport, editor, NullLogger<TemplateMailSender>.Instance);
        using var attempts = new StaffPreviewMailAttempts();
        var dates = Options.Create(Convention);
        var reader = new SignupStatusReader(db, dates, clock);
        var evaluation = ParticipantModuleTestServices.Resolve<SignupEvaluation>(db, dates);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["TemplateMail:LoginUrl"] = "https://fastasys.example.invalid/login",
        }).Build();
        var controller = new StaffSignupPreviewMailController(db, evaluation, reader, new SignupRegistrationSummary(db),
            sender, attempts, Options.Create(new SignupConfirmationMailOptions { ContactEmail = "info@example.invalid" }), config, clock)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, staff.Id.ToString())], "test")),
                },
            },
        };
        var request = new StaffSignupPreviewMailRequest(JuniorDraft("Test junior"), "da", reserve ? 0 : 250, Guid.NewGuid());
        var template = reserve ? SignupConfirmationMail.ReserveTemplate : SignupConfirmationMail.JuniorTemplate;
        var defaults = (await editor.GetAsync(template, "da", Ct)).Value!;
        Assert.Equal(0, defaults.Revision);
        communications.EmailTemplateOverrides.Add(new EmailTemplateOverride
        {
            Key = template,
            Language = "da",
            Revision = 2,
            Subject = "Historical custom template",
            Body = "{{firstName}}. {{juniorContact}}. {{registrationSummary}}. {{participantId}}. {{registrationLink}}.",
        });
        await communications.SaveChangesAsync(Ct);
        var templateBlocked = Assert.IsType<ConflictObjectResult>(await controller.Send(request, Ct));
        Assert.Equal("templateNeedsReview", JsonSerializer.SerializeToElement(templateBlocked.Value).GetProperty("reason").GetString());
        Assert.Equal(0, transport.Calls);
        // Explicit editor correction, not an automatic overwrite or a consumed delivery attempt.
        Assert.Equal(EmailTemplateStatus.Success, (await editor.UpdateAsync(template, "da", new(defaults.Subject, defaults.Body, 2), Ct)).Status);
        Assert.IsType<OkObjectResult>(await controller.Send(request, Ct));
        Assert.Equal("staff@example.invalid", transport.Recipient);
        Assert.StartsWith("[TEST]", transport.Subject);
        Assert.Contains("TESTMAIL", transport.Body);
        Assert.Contains("https://fastasys.example.invalid/management/signup-preview", transport.Body);
        Assert.DoesNotContain("#token=", transport.Body);
        Assert.DoesNotContain("guardian@example.invalid", transport.Body);
        Assert.DoesNotContain("Testjunior@example.invalid", transport.Body);
        if (reserve) { Assert.DoesNotContain("DKK", transport.Body); Assert.DoesNotContain("kr.", transport.Body); }
        else Assert.Contains("250,00 kr.", transport.Body);
        Assert.Equal(429, Assert.IsType<ObjectResult>(await controller.Send(request, Ct)).StatusCode);
        Assert.Equal(1, transport.Calls);
        Assert.Equal(count, await db.Participants.CountAsync(Ct));
        Assert.Empty(await db.SignupSubmissions.ToListAsync(Ct));
        Assert.Empty(await db.SignupConfirmationMailIntents.ToListAsync(Ct));
        Assert.Empty(await db.Payments.ToListAsync(Ct));
        await using var owner = new PaymentsDbContext(database.PaymentsOptions);
        Assert.Empty(await owner.CheckoutJobs.ToListAsync(Ct));
    }

    private sealed class ScriptedSignupMail(bool succeeds) : ITemplateMailSender
    {
        public bool IsConfigured => true;
        public int Calls { get; private set; }
        public string? Recipient { get; private set; }
        public IReadOnlyDictionary<string, string>? Values { get; private set; }
        public Task<bool> SendAsync(string key, string language, string recipient, IReadOnlyDictionary<string, string> values, CancellationToken ct, bool isTest = false)
        {
            Assert.Equal("signup-confirmation", key);
            Assert.Equal("da", language);
            Calls++;
            Recipient = recipient;
            Values = values;
            return Task.FromResult(succeeds);
        }
    }

    private sealed class EnabledCheckoutStub : IHostedPaymentOperations
    {
        public int TestParticipantId => 0;
        public bool PilotEnabled() => false;
        public bool ParticipantCheckoutEnabled() => true;
        public Task<HostedPaymentOutcome> CreateAsync(int participantId, decimal amount, PaymentContact? contact, CancellationToken ct) =>
            throw new InvalidOperationException("Signup must not call the provider.");
        public Task<HostedPaymentOutcome> PrepareParticipantAsync(int participantId, int submissionId, int expectedAmountPaid, decimal amount, PaymentContact contact, CancellationToken ct) =>
            throw new InvalidOperationException("Signup must not call the provider.");
        public Task<HostedPaymentOutcome> GetStatusAsync(string transactionId, CancellationToken ct) =>
            throw new InvalidOperationException("Signup must not call the provider.");
        public Task<HostedPaymentResponse?> ReadPreparedAsync(int participantId, string transactionId, decimal amount, CancellationToken ct) =>
            throw new InvalidOperationException("Signup must not call the provider.");
    }

    [Fact]
    public async Task RepeatedPriceEstimates_DoNotStoreADraft_AndUseTheReviewedPriceRules()
    {
        using var db = await FormAsync();
        var controller = Signup(db);
        var quoteRequest = new SignupQuoteRequestDto(NewSignup(), "da", null);
        var (status, quote) = Result(await controller.Quote(quoteRequest, Ct));
        Assert.Equal(200, status);
        Assert.Equal(new SignupQuoteDto(430, 0), quote);

        var activity = await db.Activities.SingleAsync(Ct);
        activity.Price = 80;
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        var (_, newQuote) = Result(await controller.Quote(quoteRequest, Ct));
        Assert.Equal(new SignupQuoteDto(480, 0), newQuote);

        var incomplete = NewSignup();
        incomplete["practical"]!["fornavn"] = "";
        var (_, noQuote) = Result(await controller.Quote(new SignupQuoteRequestDto(incomplete, "da", null), Ct));
        Assert.Equal(new SignupQuoteDto(null, null, "incomplete"), noQuote);
        Assert.Empty(db.ChangeTracker.Entries<Participant>());
        Assert.Empty(await db.Participants.ToListAsync(Ct));
        Assert.Empty(await db.SignupSubmissions.ToListAsync(Ct));
        Assert.Empty(await db.SignupConfirmationMailIntents.ToListAsync(Ct));
        var review = Result(
            await controller.Submit(new SignupSubmitRequestDto { Signup = NewSignup(), Language = "da" }, Ct)
        ).Value;
        Assert.Equal(newQuote.Total, review.Result.Total);
        Assert.NotNull(review.Token);
    }

    [Fact]
    public async Task EditingEstimate_UsesOnlyAuthenticatedParticipant_AndDoesNotMutateTheAccount()
    {
        using var db = await FormAsync();
        await ExistingAsync(db, 1);
        await ExistingAsync(db, 2);
        var quoteAccess = new SignupQuoteAccess(new EphemeralDataProtectionProvider(), clock);
        var controller = Signup(db, quoteAccess);

        var (_, refused) = Result(await controller.Load(new SignupLoadRequestDto { Id = "1", Password = "bad" }, Ct));
        Assert.Null(refused.QuoteAccess);

        var (_, loaded) = Result(await controller.Load(new SignupLoadRequestDto { Id = "1", Password = "123456" }, Ct));
        Assert.NotNull(loaded.QuoteAccess);
        var existing = await db.Participants.SingleAsync(p => p.Id == 1, Ct);
        existing.FailedPasswordAttempts = 2;
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        var quoteRequest = new SignupQuoteRequestDto(NewSignup(), "da", loaded.QuoteAccess);
        var (status, quote) = Result(await controller.Quote(quoteRequest, Ct));
        Assert.Equal(200, status);
        Assert.Equal(new SignupQuoteDto(430, 100), quote);
        Assert.Empty(db.ChangeTracker.Entries<Participant>());
        var after = await db.Participants.AsNoTracking().SingleAsync(p => p.Id == 1, Ct);
        Assert.Equal(("Før", 100, 2), (after.FirstName, after.AmountPaid, after.FailedPasswordAttempts));
        Assert.Empty(await db.SignupSubmissions.ToListAsync(Ct));

        // A differently keyed issuer (restart or another environment) fails closed.
        var otherIssuer = new SignupQuoteAccess(new EphemeralDataProtectionProvider(), clock);
        Assert.Equal(401, Result(await Signup(db, otherIssuer).Quote(quoteRequest, Ct)).Status);
        Assert.Equal(401, Result(await controller.Quote(quoteRequest with { QuoteAccess = "not-a-token" }, Ct)).Status);

        // A lock or code renewal revokes access immediately, without trying a password.
        existing = await db.Participants.SingleAsync(p => p.Id == 1, Ct);
        existing.PasswordLockedUntil = clock.Now.UtcDateTime.AddMinutes(15);
        await db.SaveChangesAsync(Ct);
        Assert.Equal(401, Result(await controller.Quote(quoteRequest, Ct)).Status);
        ParticipantPasswords.Renew(existing);
        await db.SaveChangesAsync(Ct);
        Assert.Equal(401, Result(await controller.Quote(quoteRequest, Ct)).Status);

        var renewedAccess = quoteAccess.Issue(existing);
        Assert.NotNull(renewedAccess);
        clock.Now += TimeSpan.FromMinutes(31);
        Assert.Equal(401, Result(await controller.Quote(quoteRequest with { QuoteAccess = renewedAccess }, Ct)).Status);
        Assert.Empty(await db.SignupSubmissions.ToListAsync(Ct));
    }

    [PostgresFact]
    public async Task ExistingSignupEditCutoffUsesOrdinaryDeadlineEvenWhenNewLateSignupIsOpen()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await FormAsync(database.Options);
        await ExistingAsync(db, 5);
        var quoteAccess = new SignupQuoteAccess(new EphemeralDataProtectionProvider(), clock);
        var controller = Signup(db, quoteAccess);
        clock.Now = new DateTimeOffset(2027, 2, 28, 22, 59, 59, TimeSpan.Zero); // Last second before midnight in Copenhagen.
        var loaded = Result(await controller.Load(new SignupLoadRequestDto { Id = "5", Password = "123456" }, Ct)).Value;
        var quote = new SignupQuoteRequestDto(NewSignup(), "da", loaded.QuoteAccess);
        Assert.Equal(200, Result(await controller.Quote(quote, Ct)).Status);
        var token = await SubmitAsync(db, NewSignup(), Info(5));
        clock.Now = clock.Now.AddSeconds(1);
        Assert.Equal("signup_edit_closed", Result(await controller.Quote(quote, Ct)).Value.State);
        var edit = Result(await controller.Submit(new SignupSubmitRequestDto
        { Signup = NewSignup(), Language = "da", Info = Info(5) }, Ct));
        Assert.Equal(403, edit.Status);
        Assert.Equal("signup_edit_closed", ErrorType(edit.Value.Result.Errors));
        var confirm = await ConfirmAsync(db, token, Info(5));
        Assert.Equal(403, confirm.Status);
        Assert.Equal("signup_edit_closed", ErrorType(confirm.Response.Result.Errors));
        Assert.Null((await db.SignupSubmissions.AsNoTracking().SingleAsync(Ct)).ConfirmedAt);
        Assert.Equal("Før", (await db.Participants.AsNoTracking().SingleAsync(Ct)).FirstName);
        // The previous signup can still be fetched; no change to the separately approved late new signup window.
        Assert.Equal(200, Result(await controller.Load(new SignupLoadRequestDto { Id = "5", Password = "123456" }, Ct)).Status);
        var lateSignup = NewSignup();
        lateSignup.Remove("activity");
        var lateReview = await SubmitAsync(db, lateSignup);
        Assert.Equal(200, (await ConfirmAsync(db, lateReview)).Status);
        Assert.Equal(2, await db.Participants.CountAsync(Ct));
    }

    [PostgresFact]
    public async Task LateSignupRejectsPlannedSelectionsEvenWhenDesignerOmitsRestrictions()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await FormAsync(database.Options);
        var main = await db.SignupConfigModules.SingleAsync(module => module.Key == "main", Ct);
        var config = SignupFormJson.ParseConfig(main.Definition);
        config.Remove("main_signup_only");
        main.Definition = SignupFormJson.Serialize(config);
        await db.SaveChangesAsync(Ct);
        clock.Now = new DateTimeOffset(2027, 2, 28, 22, 59, 59, TimeSpan.Zero);
        var controller = Signup(db);
        var reviewed = await SubmitAsync(db, NewSignup());
        clock.Now = clock.Now.AddSeconds(1);
        var status = await new SignupStatusReader(db, Options.Create(Convention), clock).ReadAsync(Ct);
        Assert.True(status.IsSignupOpen);
        Assert.True(status.IsLateSignup);
        Assert.False(status.IsJuniorSignupOpen);
        var stale = await ConfirmAsync(db, reviewed);
        Assert.Equal(400, stale.Status);
        Assert.Equal("late_selection_closed", (string?)stale.Response.Result.Errors["activity"]![0]!["type"]);
        Assert.Null((await db.SignupSubmissions.SingleAsync(Ct)).ConfirmedAt);

        var crafted = NewSignup();
        crafted["food"] = new JsonObject { ["food:1"] = "1" };
        crafted["wear"] = new JsonObject { ["wear_orders"] = new JsonArray(new JsonObject { ["wear_id"] = 1, ["amount"] = 1 }) };
        var denied = Result(await controller.Submit(new SignupSubmitRequestDto { Signup = crafted, Language = "en" }, Ct));
        Assert.Equal(400, denied.Status);
        Assert.Null(denied.Value.Token);
        foreach (var page in new[] { "activity", "food", "wear" })
            Assert.Equal("late_selection_closed", (string?)denied.Value.Result.Errors[page]![0]!["type"]);
        Assert.Empty(await db.Participants.ToListAsync(Ct));

        var late = NewSignup();
        late.Remove("activity");
        var fresh = Result(await controller.Submit(new SignupSubmitRequestDto { Signup = late, Language = "da" }, Ct));
        Assert.Equal(200, fresh.Status);
        Assert.Equal(400, fresh.Value.Result.Total);
        var confirmed = await ConfirmAsync(db, fresh.Value.Token!);
        Assert.Equal(200, confirmed.Status);
        Assert.Equal(400, confirmed.Response.Result.Total);
        Assert.Empty(await db.ScheduleSignups.ToListAsync(Ct));
        Assert.Empty(await db.ParticipantFoods.ToListAsync(Ct));
        Assert.Empty(await db.ParticipantWearOrders.ToListAsync(Ct));
        Assert.Empty(await db.Payments.ToListAsync(Ct));
        var junior = late.DeepClone().AsObject();
        junior["practical"]!["participant"] = "Juniordeltager";
        var refusedJunior = Result(await controller.Submit(new SignupSubmitRequestDto { Signup = junior, Language = "da" }, Ct));
        Assert.Equal(400, refusedJunior.Status);
        Assert.Equal("late_selection_closed", (string?)refusedJunior.Value.Result.Errors["practical"]![0]!["type"]);
        Assert.Single(await db.Participants.ToListAsync(Ct));
    }

    [Fact]
    public async Task Quotes_WhenClosed_DontReturnATotal()
    {
        using var db = await FormAsync();
        (await db.SignupSettings.SingleAsync(Ct)).IsOpen = false;
        await db.SaveChangesAsync(Ct);
        var (status, response) = Result(await Signup(db).Quote(new SignupQuoteRequestDto(NewSignup(), "da", null), Ct));
        Assert.Equal(403, status);
        Assert.Equal(new SignupQuoteDto(null, null, "signup_closed"), response);
        Assert.Empty(await db.SignupSubmissions.ToListAsync(Ct));
    }

    [PostgresFact]
    public async Task StoredDatesDriveStatusConfigQuoteAndConfirmationAcrossCopenhagenMidnight()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await FormAsync(database.Options);
        var settings = await db.SignupSettings.SingleAsync(Ct);
        settings.DatesRevision = 1;
        settings.SignupStart = new DateOnly(2027, 2, 16);
        settings.SignupEnd = new DateOnly(2027, 2, 16);
        settings.ConventionStart = Convention.Start;
        settings.ConventionEnd = Convention.End;
        settings.PayByDay = new DateOnly(2027, 3, 19);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        var controller = Signup(db);
        var status = new SignupStatusController(new SignupStatusReader(db, Options.Create(Convention), clock));
        var quote = new SignupQuoteRequestDto(NewSignup(), "da", null);
        var submit = new SignupSubmitRequestDto { Signup = NewSignup(), Language = "da" };

        // One second before the stored opening day. The environment default would already be open.
        clock.Now = new DateTimeOffset(2027, 2, 15, 22, 59, 59, TimeSpan.Zero);
        Assert.False(Result(await status.Get(Ct)).Value.IsSignupOpen);
        Assert.Equal(403, Result(await controller.Quote(quote, Ct)).Status);
        Assert.Equal(403, Result(await controller.Submit(submit, Ct)).Status);
        var (_, config) = Result(await controller.GetConfig("main", Ct));
        Assert.Equal("2027-02-16", (string?)config["signup_end"]);
        Assert.Equal("2027-03-19", (string?)config["paybyday"]);

        clock.Now = clock.Now.AddSeconds(1);
        var (_, opening) = Result(await status.Get(Ct));
        Assert.True(opening.IsSignupOpen);
        Assert.False(opening.IsLateSignup);
        Assert.Equal(new SignupQuoteDto(430, 0), Result(await controller.Quote(quote, Ct)).Value);
        Assert.Empty(await db.SignupSubmissions.ToListAsync(Ct));
        var (reviewStatus, review) = Result(await controller.Submit(submit, Ct));
        Assert.Equal(200, reviewStatus);
        Assert.Equal(430, review.Result.Total);

        // At the next Copenhagen midnight ordinary registration ends; the fixture's activity is no longer offered.
        clock.Now = clock.Now.AddDays(1);
        var (_, late) = Result(await status.Get(Ct));
        Assert.True(late.IsSignupOpen);
        Assert.True(late.IsLateSignup);
        var (changedStatus, changed) = await ConfirmAsync(db, review.Token!);
        Assert.Equal(400, changedStatus);
        Assert.Equal("late_selection_closed", (string?)changed.Result.Errors["activity"]![0]!["type"]);
        Assert.Empty(await db.Participants.ToListAsync(Ct));

        var lateSignup = NewSignup();
        lateSignup.Remove("activity");
        var lateEstimate = Result(await controller.Quote(new SignupQuoteRequestDto(lateSignup, "da", null), Ct));
        Assert.Equal(new SignupQuoteDto(400, 0), lateEstimate.Value);
        var lateToken = await SubmitAsync(db, lateSignup);
        var (confirmedStatus, confirmed) = await ConfirmAsync(db, lateToken);
        Assert.Equal(200, confirmedStatus);
        Assert.Equal(400, confirmed.Result.Total);
        Assert.Single(await db.Participants.ToListAsync(Ct));
    }

    [PostgresFact]
    public async Task ConfiguredTicketFeeAppliesThroughQuoteReviewConfirmAndPrefill()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await FormAsync(database.Options);
        var page = await db.SignupFormPages.SingleAsync(entry => entry.Key == "entry", Ct);
        page.Definition = SignupFormJson.Serialize(
            Page(
                2,
                null,
                Item("entry:partout"),
                Item("entry:1"),
                Item("sleeping:1"),
                Item("misc:ticket_fee") with { Type = "hidden" }
            )
        );
        const int sleeping = 5;
        const int fee = 6;
        db.TicketTypes.AddRange(
            Ticket(sleeping, "Overnatning - Enkelt", 85, TicketKind.Sleeping, partout: false),
            Ticket(fee, "Billetgebyr", 15, TicketKind.TicketFee, partout: false)
        );
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        var signup = NewSignup();
        signup["entry"] = new JsonObject { ["entry:1"] = "on", ["sleeping:1"] = "on" };
        signup["activity"]!.AsObject().Remove("activity:10");
        var controller = Signup(db);
        var (quoteStatus, quote) = Result(await controller.Quote(new SignupQuoteRequestDto(signup, "da", null), Ct));
        Assert.Equal(200, quoteStatus);
        Assert.Equal(new SignupQuoteDto(220, 0), quote);
        Assert.Null(signup["entry"]!["misc:ticket_fee"]);
        Assert.Empty(await db.SignupSubmissions.ToListAsync(Ct));
        Assert.Empty(await db.Participants.ToListAsync(Ct));

        var token = await SubmitAsync(db, signup);
        Assert.Empty(await db.Participants.ToListAsync(Ct));
        var (confirmStatus, receipt) = await ConfirmAsync(db, token);
        Assert.Equal(200, confirmStatus);
        Assert.Equal(220, receipt.Result.Total);
        Assert.Equal(0, receipt.Result.Paid);
        var participant = await SignupPrefill.WithSignup(db.Participants.AsNoTracking()).SingleAsync(Ct);
        Assert.Equal([DayTicket, sleeping, fee], participant.Tickets.Select(ticket => ticket.TicketTypeId).Order());

        var (loadStatus, loaded) = await LoadAsync(
            db,
            participant.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            receipt.Info!.Password!
        );
        Assert.Equal(200, loadStatus);
        Assert.Equal("on", (string?)loaded.Signup["entry:1"]);
        Assert.Equal("on", (string?)loaded.Signup["sleeping:1"]);
    }

    [PostgresFact]
    public async Task ConfirmedSignupFlowsThroughNightlyAssignmentsToParticipantSheetInPostgres()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await AssertLodgingRoundTrip(database.Options);
    }

    private async Task AssertLodgingRoundTrip(DbContextOptions<FastasysDbContext> options)
    {
        await using var db = await FormAsync(options);
        var lastDay = Convention.Start!.Value.AddDays(4);
        var dates = Options.Create(new ConventionOptions
        {
            Start = Convention.Start,
            End = lastDay,
            SignupStart = Convention.SignupStart,
            SignupEnd = Convention.SignupEnd
        });
        var page = await db.SignupFormPages.SingleAsync(entry => entry.Key == "entry", Ct);
        page.Definition = SignupFormJson.Serialize(Page(2, null, Item("entry:partout"),
            Item("sleeping:1"), Item("sleeping:5"), Item("sleeping:partout"), Item("sleeping_area:regular")));
        var firstNight = Ticket(5, "Wednesday", 85, TicketKind.Sleeping, partout: false);
        var lastNight = Ticket(6, "Sunday", 85, TicketKind.Sleeping, partout: false, offered: false);
        lastNight.Day = lastDay;
        var fullStay = Ticket(7, "Whole festival", 200, TicketKind.Sleeping, partout: true);
        db.TicketTypes.AddRange(firstNight, lastNight, fullStay);
        var hallOne = new Room { Name = "Hal 1", AllowsSleeping = true, SleepingCapacity = 5, LodgingRoomType = "regular" };
        var hallTwo = new Room { Name = "Hal 2", AllowsSleeping = true, SleepingCapacity = 5, LodgingRoomType = "regular" };
        db.Rooms.AddRange(hallOne, hallTwo);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        var signupController = SignupModuleTestServices.Create(db, dates, clock, guard);
        async Task<int> Register(string email, JsonObject entry)
        {
            var signup = NewSignup();
            signup["practical"]!["email"] = email;
            signup["activity"]!.AsObject().Remove("activity:10");
            entry["entry:partout"] = "on";
            entry["sleeping_area:regular"] = "on";
            signup["entry"] = entry;
            var (submitStatus, submitted) = Result(await signupController.Submit(
                new SignupSubmitRequestDto { Signup = signup, Language = "da" }, Ct));
            Assert.True(submitStatus == 200, submitted.Result.Errors.ToJsonString());
            var (confirmStatus, confirmed) = Result(await signupController.Confirm(new() { Token = submitted.Token! }, Ct));
            Assert.Equal(200, confirmStatus);
            return Assert.IsType<int>(confirmed.Info!.Id);
        }

        var fullStayGuest = await Register("partout@example.invalid", new JsonObject { ["sleeping:partout"] = "on" });
        var planner = new LodgingController(ParticipantModuleTestServices.Resolve<LodgingQueries>(db, dates), ParticipantModuleTestServices.Resolve<SaveLodgingAssignments>(db, dates), ParticipantModuleTestServices.Resolve<ApplyDefaultLodging>(db, dates), ParticipantModuleTestServices.Resolve<ChangeLodgingGroup>(db, dates))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
                        [new System.Security.Claims.Claim("privilege", "lodging_edit")], "test")),
                },
            },
        };
        var withoutLastOffer = (await planner.GetPlanner(Ct)).Value!;
        var fullStayNights = Enumerable.Range(0, 4).Select(Convention.Start.Value.AddDays).ToArray();
        Assert.Equal(fullStayNights, withoutLastOffer.Nights);
        Assert.Equal([.. fullStayNights, lastDay], withoutLastOffer.StatisticsNights);
        Assert.Equal(fullStayNights, withoutLastOffer.Participants.Single(person => person.Id == fullStayGuest).RequestedNights);
        Assert.Empty(withoutLastOffer.Assignments);
        Assert.IsType<BadRequestObjectResult>((await planner.UpdateAssignments(new([
            new(fullStayGuest, lastDay, hallOne.Id, "assigned"),
        ]), Ct)).Result);

        var finalOffer = await db.TicketTypes.SingleAsync(type => type.Id == lastNight.Id, Ct);
        finalOffer.IsOfferedInSignup = true;
        await db.SaveChangesAsync(Ct);
        var guest = await Register("nightly@example.invalid", new JsonObject { ["sleeping:1"] = "on", ["sleeping:5"] = "on" });
        var before = (await planner.GetPlanner(Ct)).Value!;
        Assert.Equal([.. fullStayNights, lastDay], before.Nights);
        Assert.Equal(before.Nights, before.StatisticsNights);

        // A terminal cleanup Monday is never a statistics column. Even if configured, a Monday
        // sleeping ticket remains available to the planner under the existing rules.
        var monday = lastDay.AddDays(1);
        var mondayPlanner = new LodgingController(ParticipantModuleTestServices.Resolve<LodgingQueries>(db, Options.Create(new ConventionOptions { Start = Convention.Start, End = monday })), ParticipantModuleTestServices.Resolve<SaveLodgingAssignments>(db, Options.Create(new ConventionOptions { Start = Convention.Start, End = monday })), ParticipantModuleTestServices.Resolve<ApplyDefaultLodging>(db, Options.Create(new ConventionOptions { Start = Convention.Start, End = monday })), ParticipantModuleTestServices.Resolve<ChangeLodgingGroup>(db, Options.Create(new ConventionOptions { Start = Convention.Start, End = monday })))
        {
            ControllerContext = planner.ControllerContext,
        };
        var withoutMondayOffer = (await mondayPlanner.GetPlanner(Ct)).Value!;
        Assert.Equal(before.StatisticsNights, withoutMondayOffer.StatisticsNights);
        Assert.DoesNotContain(monday, withoutMondayOffer.Nights);
        var mondayTicket = Ticket(8, "Monday cleanup", 85, TicketKind.Sleeping, partout: false);
        mondayTicket.Day = monday;
        db.TicketTypes.Add(mondayTicket);
        await db.SaveChangesAsync(Ct);
        var withMondayOffer = (await mondayPlanner.GetPlanner(Ct)).Value!;
        Assert.Equal(before.StatisticsNights, withMondayOffer.StatisticsNights);
        Assert.Equal(monday, withMondayOffer.Nights[^1]);
        Assert.Equal(lastDay, withMondayOffer.Participants.Single(person => person.Id == fullStayGuest).RequestedNights[^1]);
        Assert.Equal([Convention.Start.Value, lastDay], before.Participants.Single(person => person.Id == guest).RequestedNights);
        Assert.Equal(fullStayNights, before.Participants.Single(person => person.Id == fullStayGuest).RequestedNights);
        Assert.IsType<BadRequestObjectResult>((await planner.UpdateAssignments(new([
            new(fullStayGuest, lastDay, hallOne.Id, "assigned"),
        ]), Ct)).Result);

        var sheet = new ParticipantSheetController(db, ParticipantModuleTestServices.Resolve<ILodgingReadFacts>(db, dates), ParticipantModuleTestServices.Resolve<Fastasys.ApiService.Modules.HeroForce.Contracts.IHeroShiftFacts>(db));
        Assert.Empty((await sheet.Get(guest, Ct)).Value!.Lodging);
        var saved = await planner.UpdateAssignments(new([
            new(guest, Convention.Start.Value, hallOne.Id, "assigned"),
            new(guest, lastDay, hallTwo.Id, "assigned"),
        ]), Ct);
        Assert.NotNull(saved.Value);
        db.ChangeTracker.Clear();
        Assert.Equal([new LodgingNight(Convention.Start.Value, "Hal 1"), new LodgingNight(lastDay, "Hal 2")],
            (await sheet.Get(guest, Ct)).Value!.Lodging);
        Assert.Empty((await sheet.Get(fullStayGuest, Ct)).Value!.Lodging);

        // A ticket removed by a later edit must not be presented as a current bed on the sheet.
        var obsoleteTicket = await db.ParticipantTickets.SingleAsync(ticket => ticket.ParticipantId == guest
            && ticket.TicketTypeId == lastNight.Id, Ct);
        db.ParticipantTickets.Remove(obsoleteTicket);
        await db.SaveChangesAsync(Ct);
        Assert.Equal(new LodgingNight(Convention.Start.Value, "Hal 1"), Assert.Single((await sheet.Get(guest, Ct)).Value!.Lodging));
    }

    // --- Confirm ---

    [Fact]
    public async Task ConfirmingANewSignup_CreatesTheParticipant_AndShowsTheirPasswordOnce()
    {
        // S1: the previous system stored the password in plain text; only a BCrypt hash is kept
        using var db = await FormAsync();
        var token = await SubmitAsync(db, NewSignup());

        var (status, response) = await ConfirmAsync(db, token);

        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Equal(1, response.Info!.Id);
        Assert.Matches("^[1-9][0-9]{5}$", response.Info.Password);
        Assert.Equal(430, response.Result.Total);

        var participant = await SignupPrefill.WithSignup(db.Participants.AsNoTracking()).SingleAsync(Ct);
        Assert.Equal("Test", participant.FirstName);
        Assert.NotEqual(response.Info.Password, participant.PasswordHash);
        Assert.True(BCrypt.Net.BCrypt.Verify(response.Info.Password, participant.PasswordHash));
        Assert.Equal(OnTime.UtcDateTime, participant.CreatedAt);
        Assert.Equal(OnTime.UtcDateTime, participant.SignedUpAt);
        Assert.Equal(OnTime.UtcDateTime, participant.GdprAcceptedAt);
        Assert.Equal(430, participant.OriginalPrice);
        Assert.Equal([Partout], participant.Tickets.Select(ticket => ticket.TicketTypeId));
        var wish = Assert.Single(participant.Signups);
        Assert.Equal((Schedule, RunSeatRole.Player, 1), (wish.ScheduleId, wish.Role, wish.Priority));
        var hero = Assert.Single(participant.HeroAvailability);
        Assert.Equal(
            (new DateOnly(2027, 3, 25), HeroPeriod.Morning, (int?)null),
            (hero.Date, hero.Period, hero.CategoryId)
        );
        Assert.Equal([ParticipantLanguage.Danish], participant.ActivityLanguages);

        var submission = await db.SignupSubmissions.SingleAsync(Ct);
        Assert.Equal(OnTime.UtcDateTime, submission.ConfirmedAt);
        Assert.Equal(1, submission.ParticipantId);
    }

    [Fact]
    public async Task ANewParticipant_GetsTheLowestFreeNumber()
    {
        using var db = await FormAsync();
        await ExistingAsync(db, 1);
        await ExistingAsync(db, 3);

        var (_, response) = await ConfirmAsync(db, await SubmitAsync(db, NewSignup()));

        Assert.Equal(2, response.Info!.Id);
    }

    [Fact]
    public async Task AToken_IsConfirmedOnce()
    {
        // Agreed 2026-12-07; the previous system made a second participant
        using var db = await FormAsync();
        var token = await SubmitAsync(db, NewSignup());
        await ConfirmAsync(db, token);

        var (status, response) = await ConfirmAsync(db, token);

        Assert.Equal(StatusCodes.Status409Conflict, status);
        Assert.Equal("already_confirmed", ErrorType(response.Result.Errors));
        Assert.Null(response.Info);
        Assert.Equal(1, await db.Participants.CountAsync(Ct));
    }

    [Fact]
    public async Task AnUnknownToken_IsNotFound()
    {
        using var db = await FormAsync();

        var (status, response) = await ConfirmAsync(db, new string('a', 64));

        Assert.Equal(StatusCodes.Status404NotFound, status);
        Assert.Equal("unknown_token", ErrorType(response.Result.Errors));
    }

    [Fact]
    public async Task NobodyCanConfirm_WhileTheSignupIsClosed()
    {
        using var db = await FormAsync();
        var token = await SubmitAsync(db, NewSignup());
        (await db.SignupSettings.SingleAsync(Ct)).IsOpen = false;
        await db.SaveChangesAsync(Ct);

        var (status, response) = await ConfirmAsync(db, token);

        Assert.Equal(StatusCodes.Status403Forbidden, status);
        Assert.Equal("signup_closed", ErrorType(response.Result.Errors));
        Assert.Empty(await db.Participants.ToListAsync(Ct));
    }

    [Fact]
    public async Task AConfirmWithErrors_WritesNothing()
    {
        // B1: the previous system wrote as it went and left an empty participant behind. The signup is run again, since things may
        // have changed since the submit (here the activity's signup closed).
        using var db = await FormAsync();
        var token = await SubmitAsync(db, NewSignup());
        (await db.Activities.SingleAsync(Ct)).CanSignUp = false;
        await db.SaveChangesAsync(Ct);

        var (status, response) = await ConfirmAsync(db, token);

        Assert.Equal(StatusCodes.Status400BadRequest, status);
        Assert.Equal("input_disabled", (string?)response.Result.Errors["activity"]![0]!["type"]);
        Assert.Null(response.Info);
        Assert.Empty(await db.Participants.ToListAsync(Ct));
        Assert.Null((await db.SignupSubmissions.SingleAsync(Ct)).ConfirmedAt);
    }

    [PostgresTheory]
    [InlineData("da")]
    [InlineData("en")]
    public async Task MultiBlockAdmissionUsesTheActualContinuationDayAndKeepsOneWish(string language)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await FormAsync(database.Options);
        (await db.SignupConfigModules.SingleAsync(m => m.Key == "activities", Ct)).Definition =
            """{"day_cutoff":4,"choices":{"prio":{"da":["1","2","3","4"],"en":["1","2","3","4"]}}}""";
        (await db.SignupFormPages.SingleAsync(page => page.Key == "entry", Ct)).Definition = SignupFormJson.Serialize(
            Page(2, null, Item("entry:partout"), Item("entry:2"), Item("entry:3")));
        var thursday = Ticket(5, "Thursday admission", 130, TicketKind.Entrance, partout: false);
        thursday.Day = Convention.Start!.Value.AddDays(1);
        var friday = Ticket(6, "Friday admission", 140, TicketKind.Entrance, partout: false);
        friday.Day = Convention.Start.Value.AddDays(2);
        db.TicketTypes.AddRange(thursday, friday);
        var main = await db.Schedules.SingleAsync(s => s.Id == Schedule, Ct);
        var night = new ScheduleBlock
        {
            StartTime = new DateTime(2027, 3, 26, 0, 30, 0, DateTimeKind.Utc),
            EndTime = new DateTime(2027, 3, 26, 1, 30, 0, DateTimeKind.Utc),
        };
        main.AdditionalBlocks.Add(night);
        await db.SaveChangesAsync(Ct);
        var draft = NewSignup();
        draft["entry"] = new JsonObject { ["entry:2"] = "on" };
        draft["activity"]!["activity:10"] = "2";
        var controller = Signup(db);
        var cutoff = Result(await controller.Submit(new SignupSubmitRequestDto { Signup = draft, Language = language }, Ct));
        Assert.True(cutoff.Status == 200, cutoff.Value.Result.Errors.ToJsonString());
        Assert.Equal(160, cutoff.Value.Result.Total);

        // The same calendar run gains a genuine Friday block after the Thursday-only review.
        main.AdditionalBlocks.Add(new ScheduleBlock
        {
            StartTime = new DateTime(2027, 3, 26, 11, 0, 0, DateTimeKind.Utc),
            EndTime = new DateTime(2027, 3, 26, 13, 0, 0, DateTimeKind.Utc),
        });
        await db.SaveChangesAsync(Ct);
        var refused = Result(await controller.Confirm(new SignupConfirmRequestDto { Token = cutoff.Value.Token }, Ct));
        Assert.Equal(400, refused.Status);
        Assert.Contains(refused.Value.Result.Errors["activity"]!.AsArray(), error => (string?)error!["type"] == "continuation_attendance");
        Assert.Empty(await db.Participants.ToListAsync(Ct));
        Assert.Empty(await db.ScheduleSignups.ToListAsync(Ct));
        var again = Result(await controller.Submit(new SignupSubmitRequestDto { Signup = draft, Language = language }, Ct));
        Assert.Equal(400, again.Status);
        Assert.Null(again.Value.Token);
        Assert.Contains(again.Value.Result.Errors["activity"]!.AsArray(), error => (string?)error!["day"] == "2027-03-26");

        draft["entry"]!["entry:3"] = "on";
        var reviewed = Result(await controller.Submit(new SignupSubmitRequestDto { Signup = draft, Language = language }, Ct));
        Assert.True(reviewed.Status == 200, reviewed.Value.Result.Errors.ToJsonString());
        Assert.Equal(300, reviewed.Value.Result.Total);
        var confirmed = Result(await controller.Confirm(new SignupConfirmRequestDto { Token = reviewed.Value.Token }, Ct));
        Assert.Equal(200, confirmed.Status);
        var wish = Assert.Single(await db.ScheduleSignups.AsNoTracking().ToListAsync(Ct));
        Assert.Equal((Schedule, RunSeatRole.Player, 2), (wish.ScheduleId, wish.Role, wish.Priority));
        Assert.Empty(await db.Payments.ToListAsync(Ct));
    }

    [PostgresTheory]
    [InlineData("da")]
    [InlineData("en")]
    public async Task MultiBlockReviewRejectsAnOverlapWithOnlyTheLaterBlockButAllowsTheGap(string language)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await FormAsync(database.Options);
        var main = await db.Schedules.Include(s => s.Activity).SingleAsync(s => s.Id == Schedule, Ct);
        main.Activity.IsTimeExclusive = true;
        main.AdditionalBlocks.Add(new ScheduleBlock { StartTime = main.StartTime.AddDays(1), EndTime = main.EndTime.AddDays(1) });
        var other = new Schedule
        {
            Id = 11,
            Activity = new Activity { Id = 2, Title = "Synthetic second game", Type = ActivityType.Scenario, IsTimeExclusive = true, MaxPlayersPerTeam = 5 },
            StartTime = main.StartTime.AddDays(1).AddHours(1),
            EndTime = main.StartTime.AddDays(1).AddHours(2),
        };
        db.Schedules.Add(other);
        await db.SaveChangesAsync(Ct);
        var draft = NewSignup();
        draft["activity"]!["activity:11"] = "1";
        var controller = Signup(db);
        var conflict = Result(await controller.Submit(new SignupSubmitRequestDto { Signup = draft, Language = language }, Ct));
        Assert.Equal(400, conflict.Status);
        Assert.Null(conflict.Value.Token);
        Assert.Contains(conflict.Value.Result.Errors["activity"]!.AsArray(), error => (string?)error!["type"] == "exclusive_overlap");
        Assert.Empty(await db.Participants.ToListAsync(Ct));

        // The gap between Thursday's primary block and Friday's continuation is not busy.
        other.StartTime = main.EndTime;
        other.EndTime = main.EndTime.AddHours(1);
        await db.SaveChangesAsync(Ct);
        var reviewed = Result(await controller.Submit(new SignupSubmitRequestDto { Signup = draft, Language = language }, Ct));
        Assert.True(reviewed.Status == 200, reviewed.Value.Result.Errors.ToJsonString());
        var confirmed = Result(await controller.Confirm(new SignupConfirmRequestDto { Token = reviewed.Value.Token }, Ct));
        Assert.Equal(200, confirmed.Status);
        var wishes = await db.ScheduleSignups.AsNoTracking().OrderBy(w => w.ScheduleId).ToListAsync(Ct);
        Assert.Equal(new[] { Schedule, 11 }, wishes.Select(w => w.ScheduleId));
        Assert.All(wishes, wish => Assert.Equal((RunSeatRole.Player, 1), (wish.Role, wish.Priority)));
    }

    [PostgresTheory]
    [InlineData("da")]
    [InlineData("en")]
    public async Task JuniorPlusReviewRejectsAnOrdinaryGameWithAConflictingSaturdayContinuation(string language)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        await SignupParticipantProfilesPostgresTests.Setup(db, 0);
        var schedule = await db.Schedules.SingleAsync(s => s.Id == 15, Ct);
        schedule.StartTime = new DateTime(2027, 3, 26, 14, 0, 0, DateTimeKind.Utc);
        schedule.EndTime = schedule.StartTime.AddHours(1);
        var later = new ScheduleBlock
        {
            StartTime = new DateTime(2027, 3, 27, 10, 0, 0, DateTimeKind.Utc),
            EndTime = new DateTime(2027, 3, 27, 11, 0, 0, DateTimeKind.Utc),
        };
        schedule.AdditionalBlocks.Add(later);
        await db.SaveChangesAsync(Ct);
        var draft = SignupParticipantProfilesPostgresTests.Draft("Juniordeltager", "2014-11-09", false, "all", true, true, false, true);
        var controller = Signup(db);
        var refused = Result(await controller.Submit(new SignupSubmitRequestDto { Signup = draft, Language = language }, Ct));
        Assert.Equal(400, refused.Status);
        Assert.Null(refused.Value.Token);
        Assert.Contains(refused.Value.Result.Errors["activity"]!.AsArray(), error => (string?)error!["type"] == "junior_continuation_overlap");
        Assert.Empty(await db.Participants.ToListAsync(Ct));
        later.StartTime = later.StartTime.AddHours(4);
        later.EndTime = later.EndTime.AddHours(4);
        await db.SaveChangesAsync(Ct);
        var allowed = Result(await controller.Submit(new SignupSubmitRequestDto { Signup = draft, Language = language }, Ct));
        Assert.True(allowed.Status == 200, allowed.Value.Result.Errors.ToJsonString());
        Assert.NotNull(allowed.Value.Token);
    }

    [PostgresTheory]
    [InlineData(59, 250, 409)]
    [InlineData(69, 0, 400)]
    public async Task JuniorConfirmationsSerializeAtAcceptedAndReserveLimits(int existing, int price, int refusedStatus)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var setup = await FormAsync(database.Options);
        const int junior = 5;
        const int reserve = 6;
        await ConfigureJuniorFormAsync(setup, existing);
        var firstToken = await SubmitAsync(setup, JuniorDraft("First junior"));
        var secondToken = await SubmitAsync(setup, JuniorDraft("Second junior"));

        // The first confirmation owns the quota lock; the second has independently reviewed the same count.
        var firstSignal = new JuniorQuotaLockAttempt(pauseAfterAcquisition: true);
        var secondSignal = new JuniorQuotaLockAttempt(pauseAfterAcquisition: false);
        await using var firstDb = new FastasysDbContext(new DbContextOptionsBuilder<FastasysDbContext>(database.Options)
            .AddInterceptors(firstSignal).Options);
        await using var secondDb = new FastasysDbContext(new DbContextOptionsBuilder<FastasysDbContext>(database.Options)
            .AddInterceptors(secondSignal).Options);
        var links = new PublicPaymentLinks(new EphemeralDataProtectionProvider(), clock,
            Options.Create(new PublicPaymentLinkOptions { EnableHostedParticipantLinks = true, IsolatedTestDatabaseConfirmed = true }),
            new PaymentPreviewEnvironment());
        async Task<(int Status, SignupConfirmResponseDto Response)> ConfirmWithCheckout(FastasysDbContext context, string token, SignupInfoDto? info = null)
        {
            await using var owner = new PaymentsDbContext(database.PaymentsOptions);
            var queue = new ParticipantCheckoutQueue(owner, clock, new EnabledCheckoutStub());
            var controller = SignupModuleTestServices.Create(context, Options.Create(Convention), clock, guard,
                paymentLinks: links, checkoutQueue: queue);
            var (status, response) = Result(await controller.Confirm(new SignupConfirmRequestDto { Token = token, Info = info }, Ct));
            return (status, response);
        }
        var first = ConfirmWithCheckout(firstDb, firstToken);
        Task<(int Status, SignupConfirmResponseDto Response)>? second = null;
        try
        {
            await firstSignal.Acquired.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            second = ConfirmWithCheckout(secondDb, secondToken);
            await secondSignal.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            Assert.False(second.IsCompleted);
            Assert.False(secondSignal.Acquired.Task.IsCompleted);
        }
        finally
        {
            firstSignal.Continue.TrySetResult();
        }
        var winner = await first.WaitAsync(TimeSpan.FromSeconds(15), Ct);
        var loser = await second!.WaitAsync(TimeSpan.FromSeconds(15), Ct);
        Assert.Equal(200, winner.Status);
        Assert.Equal(price, winner.Response.Result.Total);
        if (existing == 59)
            Assert.True(links.Read(winner.Response.PaymentLink!["/payment#token=".Length..])!.Hosted);
        else Assert.Null(winner.Response.PaymentLink);
        Assert.Equal(refusedStatus, loser.Status);
        Assert.Null(loser.Response.Info);
        Assert.Null(loser.Response.PaymentLink);
        if (existing == 59)
            Assert.Equal("price_changed", ErrorType(loser.Response.Result.Errors));
        else
            Assert.Contains(loser.Response.Result.Errors["practical"]!.AsArray(), error => (string?)error!["type"] == "option_disabled");

        await using var verify = new FastasysDbContext(database.Options);
        Assert.Equal(existing + 1, await verify.Participants.CountAsync(p => p.CategoryId == ParticipantCategory.JuniorId && !p.IsAnnulled, Ct));
        Assert.Equal(existing == 59 ? junior : reserve, await verify.ParticipantTickets.Select(ticket => ticket.TicketTypeId).SingleAsync(Ct));
        Assert.Equal(1, await verify.SignupSubmissions.CountAsync(submission => submission.ConfirmedAt != null, Ct));
        Assert.Null((await verify.SignupSubmissions.SingleAsync(submission => submission.Token == secondToken, Ct)).ConfirmedAt);

        if (existing == 59)
        {
            // A fresh explicit review accepts the reserve price rather than silently changing the earlier review.
            var refreshed = await SubmitAsync(verify, JuniorDraft("Second junior"));
            var reserved = await ConfirmWithCheckout(verify, refreshed);
            Assert.Equal(200, reserved.Status);
            Assert.Equal(0, reserved.Response.Result.Total);
            Assert.Null(reserved.Response.PaymentLink);
            Assert.Equal(1, await verify.ParticipantTickets.CountAsync(ticket => ticket.TicketTypeId == reserve, Ct));

            var editToken = await SubmitAsync(verify, JuniorDraft("First junior"), winner.Response.Info);
            var edited = await ConfirmWithCheckout(verify, editToken, winner.Response.Info);
            Assert.Equal(200, edited.Status);
            Assert.Equal(250, edited.Response.Result.Total);
            Assert.NotNull(edited.Response.PaymentLink);
            Assert.Equal(existing + 2, await verify.Participants.CountAsync(p => p.CategoryId == ParticipantCategory.JuniorId && !p.IsAnnulled, Ct));
            Assert.Equal(1, await verify.ParticipantTickets.CountAsync(ticket => ticket.TicketTypeId == junior, Ct));
        }
        else
        {
            // The final committed reserve place closes new Junior reviews.
            var closed = Result(await Signup(verify).Submit(new SignupSubmitRequestDto { Signup = JuniorDraft("Closed junior"), Language = "da" }, Ct));
            Assert.Equal(400, closed.Status);
            Assert.Null(closed.Value.Token);
        }

        await using var paymentDb = new PaymentsDbContext(database.PaymentsOptions);
        var jobs = await paymentDb.CheckoutJobs.AsNoTracking().ToListAsync(Ct);
        Assert.Equal(existing == 59 ? 2 : 0, jobs.Count);
        if (existing == 59) Assert.All(jobs, job => Assert.Equal(winner.Response.Info!.Id, job.ParticipantId));
        Assert.Empty(await paymentDb.Payments.AsNoTracking().ToListAsync(Ct));

    }

    [PostgresTheory]
    [InlineData("da", true, false)]
    [InlineData("en", true, false)]
    [InlineData("da", false, false)]
    [InlineData("en", true, true)]
    public async Task StaffMaySelectAnyJuniorReserveAndOnlyOneOfferCommits(string language, bool sendOffer, bool editAfterOffer)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        await SignupParticipantProfilesPostgresTests.Setup(db, 60);
        JsonObject Draft(string name, bool extras)
        {
            var draft = SignupParticipantProfilesPostgresTests.Draft("Juniordeltager", "2014-11-09", false, extras ? "all" : "none", extras, extras, false, extras);
            draft["practical"]!["fornavn"] = name;
            draft["practical"]!["email"] = $"{name.Replace(" ", "")}@example.invalid";
            return draft;
        }
        async Task<SignupInfoDto> Reserve(JsonObject draft, int total)
        {
            var reviewed = Result(await Signup(db).Submit(new SignupSubmitRequestDto { Signup = draft, Language = language }, Ct));
            Assert.Equal(200, reviewed.Status);
            Assert.Equal(total, reviewed.Value.Result.Total);
            var confirmed = Result(await Signup(db).Confirm(new SignupConfirmRequestDto { Token = reviewed.Value.Token }, Ct));
            Assert.Equal(200, confirmed.Status);
            Assert.Null(confirmed.Value.PaymentLink);
            return confirmed.Value.Info!;
        }
        var first = await Reserve(Draft("First junior", false), 0);
        var secondDraft = Draft("Second junior", true);
        var second = await Reserve(secondDraft, 285);
        var cancelled = await db.Participants.FirstAsync(p => !p.IsAnnulled && p.FirstName == "Existing synthetic Junior 1", Ct);
        cancelled.IsAnnulled = true;
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        var (loadBeforeStatus, loadBefore) = await LoadAsync(db, second.Id!.Value.ToString(), second.Password!);
        Assert.Equal(200, loadBeforeStatus);
        // A newly registering participant cannot leapfrog the reserve list after the vacancy appears.
        var fresh = Result(await Signup(db).Submit(new SignupSubmitRequestDto { Signup = Draft("New junior", false), Language = language }, Ct));
        Assert.Equal(0, fresh.Value.Result.Total);
        Assert.Equal(200, fresh.Status);
        var keys = new EphemeralDataProtectionProvider();
        var environment = new PaymentPreviewEnvironment { EnvironmentName = Environments.Production };
        var delivery = Options.Create(new SignupConfirmationMailOptions
        {
            DispatchEnabled = true,
            ProductionApproved = true,
            PublicBaseUrl = "https://fastasys.example.invalid",
            RegistrationUrl = "https://festival.example.invalid/signup",
            ContactEmail = "info@example.invalid",
        });
        var links = new PublicPaymentLinks(keys, clock, Options.Create(new PublicPaymentLinkOptions()), environment,
            Options.Create(new ParticipantCheckoutOptions { Enabled = true, ProductionApproved = true }));
        await using var communications = new CommunicationsDbContext(database.CommunicationsOptions);
        var transport = new PreviewTransport(true);
        var sender = new TemplateMailSender(transport, new EmailTemplateEditor(communications), NullLogger<TemplateMailSender>.Instance);
        await using var payments = new PaymentsDbContext(database.PaymentsOptions);
        var queue = new ParticipantCheckoutQueue(payments, clock, new EnabledCheckoutStub());
        Fastasys.ApiService.Modules.Signup.JuniorWaitlist.JuniorWaitlistOperations Operations(FastasysDbContext context, IParticipantCheckoutQueue checkout) => new(
            context, new SignupStatusReader(context, Options.Create(Convention), clock), ParticipantModuleTestServices.Resolve<IPaymentPriceFacts>(context),
            ParticipantModuleTestServices.Resolve<ITicketAssignmentWrites>(context), new ParticipantCoreTestServices(context),
            new SignupSubmissionTestServices(context), new SignupConfirmationCapture(new SignupRegistrationSummary(context), keys, delivery, environment),
            new EmailTemplateAvailability(), sender, checkout, links, delivery, clock,
            NullLogger<Fastasys.ApiService.Modules.Signup.JuniorWaitlist.JuniorWaitlistOperations>.Instance);
        var privilege = await db.Privileges.SingleAsync(p => p.Key == "junior_waitlist_manage", Ct);
        Assert.False(await db.RolePrivileges.AnyAsync(rp => rp.PrivilegeId == privilege.Id, Ct));
        var role = new Role { Name = "Synthetic junior staff" };
        var actor = new User { Username = "offer-staff", Email = "staff@example.invalid", IsActive = true };
        actor.UserRoles.Add(new UserRole { Role = role });
        db.Users.Add(actor);
        await db.SaveChangesAsync(Ct);
        var controller = new Fastasys.ApiService.Modules.Signup.JuniorWaitlist.JuniorWaitlistController(db, Operations(db, queue))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, actor.Id.ToString())], "test")),
                },
            },
        };
        Assert.IsType<ForbidResult>((await controller.Review(second.Id!.Value, Ct)).Result);
        db.RolePrivileges.Add(new RolePrivilege { RoleId = role.Id, PrivilegeId = privilege.Id });
        await db.SaveChangesAsync(Ct);
        // The narrow offer permission alone cannot access participant details.
        Assert.IsType<ForbidResult>((await controller.Review(second.Id!.Value, Ct)).Result);
        var participantView = await db.Privileges.SingleAsync(p => p.Key == "participant_view", Ct);
        db.RolePrivileges.Add(new RolePrivilege { RoleId = role.Id, PrivilegeId = participantView.Id });
        await db.SaveChangesAsync(Ct);
        var granted = Assert.IsType<OkObjectResult>((await controller.Review(second.Id!.Value, Ct)).Result);
        Assert.DoesNotContain("guardian@example.invalid", JsonSerializer.Serialize(granted.Value));
        var candidate = Assert.IsType<Fastasys.ApiService.Modules.Signup.JuniorWaitlist.JuniorOfferReview>(granted.Value);
        Assert.Equal(59, candidate.Occupied);
        Assert.Null(candidate.UnavailableReason);
        Assert.Equal(535, candidate.OfferTotal);
        Assert.Null(candidate.UnavailableReason);
        var request = new Fastasys.ApiService.Modules.Signup.JuniorWaitlist.JuniorOfferRequest(candidate.SubmissionId!.Value, candidate.UpdatedAt,
            candidate.ReserveTicketId, candidate.AcceptedTicketId!.Value, candidate.OfferTotal!.Value, candidate.Paid);
        Assert.Equal("changed", (await Operations(db, queue).OfferAsync(second.Id!.Value, actor.Id, request with { ExpectedTotal = 250 }, Ct)).Reason);
        Assert.Equal(0, transport.Calls);
        // The current profile's address must still match the participant-submitted email.
        var editedRecipient = await db.Participants.SingleAsync(p => p.Id == second.Id, Ct);
        editedRecipient.Email = "different@example.invalid";
        await db.SaveChangesAsync(Ct);
        Assert.Equal("notEligible", (await Operations(db, queue).OfferAsync(second.Id!.Value, actor.Id, request, Ct)).Reason);
        editedRecipient.Email = "Secondjunior@example.invalid";
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        // Choose the second reserve explicitly, not the earliest registrant.
        clock.Now = OnTime.AddMinutes(1);
        var chosenResult = Assert.IsType<OkObjectResult>(await controller.Offer(second.Id!.Value, request, Ct));
        var offered = Assert.IsType<Fastasys.ApiService.Modules.Signup.JuniorWaitlist.JuniorPlaceOffer>(chosenResult.Value);
        Assert.Equal(second.Id!.Value, offered.ParticipantId);
        Assert.Equal("notWaiting", (await Operations(db, queue).OfferAsync(second.Id!.Value, actor.Id, request, Ct)).Reason);
        // Authenticate with the participant's original password, and re-review the same real selections.
        // The new administrative revision contains no duplicated guardian/private form data.
        var (loadAfterStatus, loadAfter) = await LoadAsync(db, second.Id!.Value.ToString(), second.Password!);
        Assert.Equal(200, loadAfterStatus);
        Assert.True(JsonNode.DeepEquals(loadBefore.Signup, loadAfter.Signup), loadAfter.Signup.ToJsonString());
        Assert.Equal(7, await db.ScheduleSignups.CountAsync(s => s.ParticipantId == second.Id, Ct));
        Assert.Equal(2, await db.ParticipantWearOrders.CountAsync(w => w.ParticipantId == second.Id, Ct));
        Assert.Equal(1, await db.ParticipantFoods.CountAsync(f => f.ParticipantId == second.Id, Ct));
        var rereview = Result(await Signup(db).Submit(new SignupSubmitRequestDto { Signup = secondDraft, Language = language, Info = second }, Ct));
        Assert.True(rereview.Status == 200, rereview.Value.Result.Errors.ToJsonString());
        Assert.Equal(535, rereview.Value.Result.Total);
        Assert.IsType<NotFoundResult>((await controller.Review(second.Id!.Value, Ct)).Result);
        var after = await Operations(db, queue).ReviewAsync(first.Id!.Value, Ct);
        Assert.NotNull(after);
        Assert.Equal(60, after.Occupied);
        Assert.Equal(first.Id, after.ParticipantId);
        Assert.Equal("full", after.UnavailableReason);
        Assert.Equal(0, transport.Calls);
        Assert.Equal(new[] { 4, 13, 17 }, await db.ParticipantTickets.Where(t => t.ParticipantId == second.Id).OrderBy(t => t.TicketTypeId).Select(t => t.TicketTypeId).ToArrayAsync(Ct));
        Assert.Equal(new[] { 18 }, await db.ParticipantTickets.Where(t => t.ParticipantId == first.Id).Select(t => t.TicketTypeId).ToArrayAsync(Ct));
        Assert.Equal(1, await db.AuditEntries.CountAsync(e => e.Action == "juniorOffer", Ct));
        Assert.Equal(1, await payments.CheckoutJobs.CountAsync(Ct));
        Assert.Empty(await payments.Payments.AsNoTracking().ToListAsync(Ct));
        await db.RolePrivileges.Where(rp => rp.RoleId == role.Id).ExecuteDeleteAsync(Ct);
        Assert.IsType<ForbidResult>((await controller.Review(second.Id!.Value, Ct)).Result);
        await using var signupOwner = new SignupDbContext(database.SignupOptions);
        var intent = await signupOwner.MailIntents.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(SignupConfirmationMail.JuniorOfferTemplate, intent.TemplateKey);
        Assert.Equal(offered.SubmissionId, intent.SignupSubmissionId);
        var newRevision = await db.SignupSubmissions.AsNoTracking().SingleAsync(s => s.Id == offered.SubmissionId, Ct);
        Assert.Equal("Secondjunior@example.invalid", SignupRecipientFacts.AuthorizedRecipient(await db.Participants.AsNoTracking().SingleAsync(p => p.Id == second.Id, Ct), newRevision));
        Assert.DoesNotContain("guardian@example.invalid", newRevision.Data);
        Assert.Contains("previousSubmissionId", newRevision.Data);
        var dispatcher = new SignupConfirmationDispatch(signupOwner, clock);
        var facts = new ParticipantCheckoutFacts(db, ParticipantModuleTestServices.Resolve<IPaymentPriceFacts>(db),
            ParticipantModuleTestServices.Resolve<IParticipantTicketFacts>(db), clock);
        var worker = new SignupConfirmationProcessor(dispatcher, sender, links, queue, facts, db, keys, delivery, environment,
            NullLogger<SignupConfirmationProcessor>.Instance);
        if (sendOffer)
        {
            Assert.True(await worker.ProcessOneAsync(Ct));
            Assert.False(await worker.ProcessOneAsync(Ct));
            Assert.Equal(1, transport.Calls);
            Assert.Equal("Secondjunior@example.invalid", transport.Recipient);
            Assert.Contains("#token=", transport.Body);
            Assert.DoesNotContain("guardian@example.invalid", transport.Body);
            Assert.Contains(language == "da" ? "535,00 kr." : "DKK 535.00", transport.Body);
        }
        var withdrawal = new Fastasys.ApiService.Modules.Signup.JuniorWaitlist.JuniorWaitlistWithdrawal(db,
            ParticipantModuleTestServices.Resolve<IPaymentPriceFacts>(db), ParticipantModuleTestServices.Resolve<ITicketAssignmentWrites>(db),
            new ParticipantCoreTestServices(db), new SignupSubmissionTestServices(db), dispatcher, queue, clock,
            NullLogger<Fastasys.ApiService.Modules.Signup.JuniorWaitlist.JuniorWaitlistWithdrawal>.Instance);
        var secondId = second.Id!.Value;
        var withdrawController = new Fastasys.ApiService.Modules.Signup.JuniorWaitlist.JuniorWaitlistWithdrawalController(db, withdrawal)
        {
            ControllerContext = controller.ControllerContext,
        };
        Assert.IsType<ForbidResult>((await withdrawController.Review(secondId, Ct)).Result);
        db.RolePrivileges.AddRange(new RolePrivilege { RoleId = role.Id, PrivilegeId = privilege.Id },
            new RolePrivilege { RoleId = role.Id, PrivilegeId = participantView.Id });
        await db.SaveChangesAsync(Ct);
        if (editAfterOffer)
        {
            clock.Now = OnTime.AddMinutes(2);
            var confirmedEdit = await ConfirmAsync(db, rereview.Value.Token!, second);
            Assert.Equal(200, confirmedEdit.Status);
            Assert.Equal("offerChanged", (await withdrawal.ReviewAsync(secondId, Ct))!.UnavailableReason);
            Assert.Equal(new[] { 4, 13, 17 }, await db.ParticipantTickets.Where(t => t.ParticipantId == secondId)
                .OrderBy(t => t.TicketTypeId).Select(t => t.TicketTypeId).ToArrayAsync(Ct));
            return;
        }
        var withdrawalCandidate = Assert.IsType<Fastasys.ApiService.Modules.Signup.JuniorWaitlist.JuniorWithdrawalReview>(
            Assert.IsType<OkObjectResult>((await withdrawController.Review(secondId, Ct)).Result).Value);
        Assert.Null(withdrawalCandidate.UnavailableReason);
        Assert.Equal(285, withdrawalCandidate.OfferTotal);
        var withdrawalRequest = new Fastasys.ApiService.Modules.Signup.JuniorWaitlist.JuniorOfferRequest(
            withdrawalCandidate.SubmissionId!.Value, withdrawalCandidate.UpdatedAt, withdrawalCandidate.ReserveTicketId!.Value,
            withdrawalCandidate.AcceptedTicketId, withdrawalCandidate.OfferTotal!.Value, withdrawalCandidate.Paid);
        Assert.Equal("changed", (await withdrawal.WithdrawAsync(secondId, actor.Id, withdrawalRequest with { ExpectedTotal = 0 }, Ct)).Reason);

        // A paid, issued or capacity-blocked offer cannot be withdrawn; nothing is changed automatically.
        await db.Participants.Where(p => p.Id == secondId).ExecuteUpdateAsync(s => s.SetProperty(p => p.AmountPaid, 100), Ct);
        Assert.Equal("paymentHistory", (await withdrawal.ReviewAsync(secondId, Ct))!.UnavailableReason);
        await db.Participants.Where(p => p.Id == secondId).ExecuteUpdateAsync(s => s.SetProperty(p => p.AmountPaid, 0), Ct);
        var wearId = await db.ParticipantWearOrders.Where(w => w.ParticipantId == secondId).Select(w => w.Id).FirstAsync(Ct);
        await db.ParticipantWearOrders.Where(w => w.Id == wearId).ExecuteUpdateAsync(s => s.SetProperty(w => w.IsReceived, true), Ct);
        Assert.Equal("fulfilled", (await withdrawal.ReviewAsync(secondId, Ct))!.UnavailableReason);
        await db.ParticipantWearOrders.Where(w => w.Id == wearId).ExecuteUpdateAsync(s => s.SetProperty(w => w.IsReceived, false), Ct);
        // Historical audited bank payment reversal remains a blocker even with a zero current balance.
        var reversedBank = new Fastasys.Modules.Payments.Persistence.ParticipantBankPayment
        {
            ParticipantId = secondId,
            FestivalYear = 2027,
            BookingDate = new DateOnly(2027, 2, 15),
            BankReference = "synthetic-reversed",
            NormalizedReference = "SYNTHETIC-REVERSED",
            Amount = 100,
            RecordedAt = OnTime.UtcDateTime,
            RecordedBy = actor.Id,
            ReversedAt = clock.Now.UtcDateTime,
            ReversedBy = actor.Id,
            ReversalReason = "Synthetic reversal",
        };
        payments.BankPayments.Add(reversedBank);
        await payments.SaveChangesAsync(Ct);
        Assert.Equal("paymentHistory", (await withdrawal.ReviewAsync(secondId, Ct))!.UnavailableReason);
        Assert.Equal("paymentHistory", (await withdrawal.WithdrawAsync(secondId, actor.Id, withdrawalRequest, Ct)).Reason);
        payments.BankPayments.Remove(reversedBank);
        await payments.SaveChangesAsync(Ct);
        // Child-order replacement locks must not deadlock against the participant FK lock.
        await using (var competing = new FastasysDbContext(database.Options))
        {
            await using var childTx = await competing.Database.BeginTransactionAsync(Ct);
            await competing.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM participant_wear_orders WHERE \"Id\" = {wearId} FOR UPDATE", Ct);
            Assert.Equal("changed", (await withdrawal.WithdrawAsync(secondId, actor.Id, withdrawalRequest, Ct)).Reason);
            await childTx.RollbackAsync(Ct);
        }
        await using (var competing = new FastasysDbContext(database.Options))
        {
            await using var childTx = await competing.Database.BeginTransactionAsync(Ct);
            await competing.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"ParticipantFoods\" WHERE \"ParticipantId\" = {secondId} FOR UPDATE", Ct);
            Assert.Equal("changed", (await withdrawal.WithdrawAsync(secondId, actor.Id, withdrawalRequest, Ct)).Reason);
            await childTx.RollbackAsync(Ct);
        }
        var filler = Enumerable.Range(1, 9).Select(n => new Participant
        {
            Id = 10000 + n,
            CategoryId = ParticipantCategory.JuniorId,
            FirstName = $"Waitlist capacity test {n}",
        }).ToArray();
        db.Participants.AddRange(filler);
        await db.SaveChangesAsync(Ct);
        db.ParticipantTickets.AddRange(filler.Select(p => new ParticipantTicket { ParticipantId = p.Id, TicketTypeId = 18 }));
        await db.SaveChangesAsync(Ct);
        Assert.Equal("reserveFull", (await withdrawal.ReviewAsync(secondId, Ct))!.UnavailableReason);
        await db.Participants.Where(p => p.Id == filler[0].Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.IsAnnulled, true), Ct);

        if (sendOffer)
        {
            // A real durable attempt is synthetic, but its local closure is the exact finance path.
            var payment = new Fastasys.Modules.Payments.Persistence.Payment
            {
                ParticipantId = secondId,
                SignupSubmissionId = offered.SubmissionId,
                ExpectedAmountPaid = 0,
                Amount = 535,
                TransactionId = "synthetic-closed-offer",
                PaymentProvider = "ForeningLet",
                ProviderAccountReference = "synthetic-account",
                ProviderInvoiceId = "synthetic-invoice",
                CheckoutStage = Fastasys.Modules.Payments.Persistence.CheckoutPreparationStage.InvoiceKnown,
                Status = PaymentStatus.Pending,
            };
            payments.Payments.Add(payment);
            await payments.SaveChangesAsync(Ct);
            Assert.Equal("paymentPending", (await withdrawal.ReviewAsync(secondId, Ct))!.UnavailableReason);
            var lease = Assert.IsType<CheckoutJobLease>(await queue.ClaimAsync(Ct));
            var finance = new HostedPaymentReview(payments, clock);
            // The provider preparation fence blocks finance closure and withdrawal while it is held;
            // after verified closure, an earlier captured lease cannot start another provider call.
            await using (var preparing = await queue.TryAcquirePreparationAsync(lease, Ct))
            {
                Assert.NotNull(preparing);
                Assert.False(await finance.ReleaseExternallyClosedAsync(secondId, payment.Id, "synthetic-invoice", actor.Id, "Test verified closed", Ct));
                Assert.Equal("paymentPending", (await withdrawal.ReviewAsync(secondId, Ct))!.UnavailableReason);
            }
            Assert.True(await finance.ReleaseExternallyClosedAsync(secondId, payment.Id, "synthetic-invoice", actor.Id, "Test verified closed", Ct));
            Assert.Null(await queue.TryAcquirePreparationAsync(lease, Ct));
            Assert.Null((await withdrawal.ReviewAsync(secondId, Ct))!.UnavailableReason);
        }
        else
        {
            // The queued message cannot be emitted after manual withdrawal; an in-flight message blocks the action.
            var mailLease = Assert.IsType<SignupMailLease>(await dispatcher.ClaimAsync(Ct));
            Assert.Equal("offerMailUncertain", (await withdrawal.ReviewAsync(secondId, Ct))!.UnavailableReason);
            await dispatcher.CompleteAsync(mailLease, SignupConfirmationMailState.ReviewRequired, "synthetic uncertain", Ct);
            Assert.Equal("offerMailUncertain", (await withdrawal.ReviewAsync(secondId, Ct))!.UnavailableReason);
            Assert.True(await dispatcher.ResendAsync(offered.SubmissionId, true, Ct));
            Assert.Null((await withdrawal.ReviewAsync(secondId, Ct))!.UnavailableReason);
        }

        clock.Now = OnTime.AddMinutes(3);
        var withdrawn = Assert.IsType<Fastasys.ApiService.Modules.Signup.JuniorWaitlist.JuniorPlaceOffer>(
            Assert.IsType<OkObjectResult>(await withdrawController.Withdraw(secondId, withdrawalRequest, Ct)).Value);
        Assert.Equal(285, withdrawn.Total);
        Assert.Equal(0, withdrawn.Paid);
        Assert.Equal("notOffered", (await withdrawal.WithdrawAsync(secondId, actor.Id, withdrawalRequest, Ct)).Reason);
        Assert.Equal(new[] { 4, 13, 18 }, await db.ParticipantTickets.Where(t => t.ParticipantId == secondId)
            .OrderBy(t => t.TicketTypeId).Select(t => t.TicketTypeId).ToArrayAsync(Ct));
        Assert.Equal(7, await db.ScheduleSignups.CountAsync(s => s.ParticipantId == secondId, Ct));
        Assert.Equal(2, await db.ParticipantWearOrders.CountAsync(w => w.ParticipantId == secondId, Ct));
        Assert.Equal(1, await db.ParticipantFoods.CountAsync(f => f.ParticipantId == secondId, Ct));
        Assert.Equal(1, await db.AuditEntries.CountAsync(e => e.Action == "juniorWithdraw", Ct));
        Assert.Null(await facts.ReadAsync(secondId, offered.SubmissionId, Ct));
        Assert.Equal(ParticipantCheckoutState.Unavailable, (await queue.ReadAsync(secondId, offered.SubmissionId, Ct))!.State);
        Assert.Equal(sendOffer ? SignupConfirmationMailState.Sent : SignupConfirmationMailState.Superseded,
            (await dispatcher.ReadStatusAsync(offered.SubmissionId, Ct))!.State);
        Assert.Null(await dispatcher.ReadStatusAsync(withdrawn.SubmissionId, Ct));
        Assert.False(await worker.ProcessOneAsync(Ct));
        Assert.Equal(sendOffer ? 1 : 0, transport.Calls);
        var canReoffer = await Operations(db, queue).ReviewAsync(first.Id!.Value, Ct);
        Assert.Null(canReoffer!.UnavailableReason);
        Assert.Equal(59, canReoffer.Occupied);

    }

    private static async Task ConfigureJuniorFormAsync(FastasysDbContext setup, int existing)
    {
        const int junior = 5;
        const int reserve = 6;
        var settings = await setup.SignupSettings.SingleAsync(Ct);
        settings.DatesRevision = 1;
        settings.SignupStart = Convention.SignupStart;
        settings.SignupEnd = Convention.SignupEnd;
        settings.ConventionStart = Convention.Start;
        settings.ConventionEnd = Convention.End;
        settings.JuniorSignupStart = new DateTime(2027, 2, 1, 10, 0, 0);
        (await setup.SignupConfigModules.SingleAsync(module => module.Key == "main", Ct)).Definition =
            """{"age_kid":15,"age_young":21,"max_junior_tickets":60,"max_junior_reserve":10}""";
        var seededPractical = SignupFormSeed.ReadResources("pages").Single(page => page.Key == "practical");
        var participantChoice = SignupFormJson.ParsePage(SignupFormSeed.PageFromSeed(seededPractical.Key, seededPractical.Json))
            .Sections!.SelectMany(section => section.Items ?? []).Single(item => item.FieldKey == "participant");
        var practical = await setup.SignupFormPages.SingleAsync(page => page.Key == "practical", Ct);
        practical.Definition = SignupFormJson.Serialize(Page(1, "pronouns", participantChoice,
            Item("fornavn", required: true), Item("birthdate"), Item("email"), Item("gdpr_accept")));
        setup.SignupFormPages.RemoveRange(await setup.SignupFormPages.Where(page => page.Key != "practical").ToListAsync(Ct));
        setup.SignupFormPages.Add(Form("junior", Page(2, null, Item("junior:entrance"), Item("junior:contact_name"), Item("junior:contact_number"), Item("junior:contact_mail"))));
        setup.TicketTypes.AddRange(Ticket(junior, "Junior admission", 250, TicketKind.Junior, partout: true),
            Ticket(reserve, "Junior reserve", 0, TicketKind.JuniorReserve, partout: true));
        setup.Participants.AddRange(Enumerable.Range(1, existing).Select(n => new Participant
        {
            FirstName = $"Synthetic junior {n}",
            Email = $"junior{n}@example.invalid",
            CategoryId = ParticipantCategory.JuniorId,
        }));
        setup.Participants.Add(new Participant
        {
            FirstName = "Annulled junior",
            CategoryId = ParticipantCategory.JuniorId,
            IsAnnulled = true,
        });
        await setup.SaveChangesAsync(Ct);
    }

    private static JsonObject JuniorDraft(string name) => new()
    {
        ["practical"] = new JsonObject
        {
            ["participant"] = "Juniordeltager",
            ["birthdate"] = "2014-11-09",
            ["fornavn"] = name,
            ["email"] = $"{name.Replace(" ", "")}@example.invalid",
            ["gdpr_accept"] = "on",
            ["pronouns"] = "ask",
        },
        ["junior"] = new JsonObject
        {
            ["junior:entrance"] = "on",
            ["junior:contact_name"] = "Synthetic guardian",
            ["junior:contact_number"] = "+4512345678",
            ["junior:contact_mail"] = "guardian@example.invalid",
        },
    };

    private sealed class JuniorQuotaLockAttempt(bool pauseAfterAcquisition) : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Acquired { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> NonQueryExecutingAsync(
            System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("pg_advisory_xact_lock(", StringComparison.Ordinal)) Started.TrySetResult();
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override async ValueTask<int> NonQueryExecutedAsync(System.Data.Common.DbCommand command,
            Microsoft.EntityFrameworkCore.Diagnostics.CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("pg_advisory_xact_lock(", StringComparison.Ordinal))
            {
                Acquired.TrySetResult();
                if (pauseAfterAcquisition) await Continue.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            }
            return result;
        }
    }

    [PostgresFact]
    public async Task ConfirmationReevaluatesCancelledRunAfterWaitingForItsLock()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var setup = await FormAsync(database.Options);
        var token = await SubmitAsync(setup, NewSignup());

        // Hold the exact schedule transaction used by cancellation. Confirmation must wait
        // after locking its submission, then reject based on the committed cancellation.
        await using var cancellation = new FastasysDbContext(database.Options);
        await using var held = await ScheduleWriteLock.AcquireAsync(cancellation, Schedule);
        (await cancellation.Schedules.SingleAsync(row => row.Id == Schedule, Ct)).CancelledAt = OnTime;
        await cancellation.SaveChangesAsync(Ct);

        var signal = new ConfirmScheduleLockAttempt();
        await using var reader = new FastasysDbContext(new DbContextOptionsBuilder<FastasysDbContext>(database.Options)
            .AddInterceptors(signal).Options);
        var pending = ConfirmAsync(reader, token);
        await signal.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.False(pending.IsCompleted);
        await held!.CommitAsync(Ct);

        var (status, response) = await pending.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.Equal(StatusCodes.Status400BadRequest, status);
        Assert.NotEmpty(response.Result.Errors);
        Assert.Null(response.Info);
        await using var verify = new FastasysDbContext(database.Options);
        Assert.Empty(await verify.Participants.AsNoTracking().ToListAsync(Ct));
        Assert.Empty(await verify.ScheduleSignups.AsNoTracking().ToListAsync(Ct));
        Assert.Null((await verify.SignupSubmissions.SingleAsync(row => row.Token == token, Ct)).ConfirmedAt);
    }

    private sealed class ConfirmScheduleLockAttempt : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> NonQueryExecutingAsync(
            System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("FROM schedule", StringComparison.Ordinal)
                && command.CommandText.Contains("FOR UPDATE", StringComparison.Ordinal))
                Started.TrySetResult();
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    private async Task ArmPublicRelease(FastasysDbContext db)
    {
        var settings = await db.SignupSettings.SingleAsync(Ct);
        settings.DatesRevision = 1;
        settings.SignupStartLocal = new DateTime(2027, 2, 1, 0, 0, 0);
        settings.SignupEnd = Convention.SignupEnd;
        settings.ConventionStart = Convention.Start;
        settings.ConventionEnd = Convention.End;
        settings.PayByDay = Convention.PayByDay;
        db.SignupConfigModules.Add(new SignupConfigModule
        {
            Key = SignupPublicRelease.Key,
            Revision = 1,
            Definition = new SignupPublicRelease(1, true, 1, Convention.Start!.Value.Year).Definition(),
        });
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
    }

    private sealed class ReleaseFenceProbe(bool exclusive, bool pauseAfterAcquisition = false)
        : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Acquired { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private bool Matches(System.Data.Common.DbCommand command) => command.CommandText.Contains(
            exclusive ? "pg_advisory_xact_lock(" : "pg_advisory_xact_lock_shared(", StringComparison.Ordinal);

        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> NonQueryExecutingAsync(
            System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Matches(command)) Started.TrySetResult();
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override async ValueTask<int> NonQueryExecutedAsync(
            System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandExecutedEventData eventData,
            int result, CancellationToken cancellationToken = default)
        {
            if (Matches(command))
            {
                Acquired.TrySetResult();
                if (pauseAfterAcquisition) await Continue.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            }
            return result;
        }
    }

    private sealed class ReviewEvaluationPause : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader>> ReaderExecutingAsync(
            System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("FROM signup_form_pages", StringComparison.Ordinal))
            {
                Started.TrySetResult();
                await Continue.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            }
            return result;
        }
    }

    // Exercise the real public filter and action on the same HttpContext without external mail or payment.
    private async Task<int> ThroughPublicReleaseFilter(FastasysDbContext db, object request)
    {
        var controller = Signup(db);
        var context = new ActionContext(new DefaultHttpContext(), new Microsoft.AspNetCore.Routing.RouteData(),
            new Microsoft.AspNetCore.Mvc.Controllers.ControllerActionDescriptor());
        controller.ControllerContext = new ControllerContext(context);
        var executing = new Microsoft.AspNetCore.Mvc.Filters.ActionExecutingContext(context, [],
            new Dictionary<string, object?> { ["request"] = request }, controller);
        var result = 0;
        var filter = new RequirePublicSignupRelease(new SignupStatusReader(db, Options.Create(Convention), clock));
        await filter.OnActionExecutionAsync(executing, async () =>
        {
            result = request is SignupConfirmRequestDto confirm
                ? Result(await controller.Confirm(confirm, Ct)).Status
                : Result(await controller.Submit((SignupSubmitRequestDto)request, Ct)).Status;
            return new Microsoft.AspNetCore.Mvc.Filters.ActionExecutedContext(context, [], controller);
        });
        return executing.Result is ObjectResult denied ? denied.StatusCode ?? 200 : result;
    }

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AdminCalendarOrReleaseWriteWaitsUntilValidatedConfirmationCommits(bool changeRelease)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var setup = await FormAsync(database.Options);
        await ArmPublicRelease(setup);
        var token = await SubmitAsync(setup, NewSignup());
        var pause = new ReviewEvaluationPause();
        await using var confirmDb = new FastasysDbContext(new DbContextOptionsBuilder<FastasysDbContext>(database.Options)
            .AddInterceptors(pause).Options);
        var probe = new ReleaseFenceProbe(exclusive: true);
        await using var adminDb = new SignupDbContext(new DbContextOptionsBuilder<SignupDbContext>(database.SignupOptions)
            .AddInterceptors(probe).Options);
        var admin = new Fastasys.Modules.Signup.SignupFormData(adminDb);
        var pending = ThroughPublicReleaseFilter(confirmDb, new SignupConfirmRequestDto { Token = token });
        Task<bool>? write = null;
        try
        {
            await pause.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            write = changeRelease ? admin.SavePublicReleaseAsync(new SignupPublicRelease(1, false, 1, 2027), Ct) : SaveDates();
            await probe.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            Assert.False(probe.Acquired.Task.IsCompleted);
            Assert.False(write.IsCompleted);
        }
        finally { pause.Continue.TrySetResult(); }
        Assert.Equal(200, await pending.WaitAsync(TimeSpan.FromSeconds(15), Ct));
        Assert.True(await write!.WaitAsync(TimeSpan.FromSeconds(15), Ct));
        Assert.Equal(1, await setup.Participants.CountAsync(Ct));
        Assert.Equal(1, await setup.SignupSubmissions.CountAsync(s => s.ConfirmedAt != null, Ct));
        Assert.False((await new SignupStatusReader(setup, Options.Create(Convention), clock).ReadAsync(Ct)).PublicSignupReleased);

        async Task<bool> SaveDates() => await admin.SaveDatesAsync(new UpdateSignupDatesDto
        {
            Revision = 1,
            SignupStartLocal = new DateTime(2027, 2, 1),
            SignupEnd = Convention.SignupEnd,
            JuniorSignupStartLocal = null,
            ConventionStart = Convention.Start,
            ConventionEnd = Convention.End,
            PayByDay = Convention.PayByDay,
        }, Ct) is not null;
    }

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AdminReleaseChangeBeforeSharedFenceRejectsAlreadyFilteredPublicRequest(bool submit)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var setup = await FormAsync(database.Options);
        await ArmPublicRelease(setup);
        var token = await SubmitAsync(setup, NewSignup());
        var exclusive = new ReleaseFenceProbe(exclusive: true, pauseAfterAcquisition: true);
        await using var adminDb = new SignupDbContext(new DbContextOptionsBuilder<SignupDbContext>(database.SignupOptions)
            .AddInterceptors(exclusive).Options);
        var admin = new Fastasys.Modules.Signup.SignupFormData(adminDb);
        var write = admin.SavePublicReleaseAsync(new SignupPublicRelease(1, false, 1, 2027), Ct);
        var shared = new ReleaseFenceProbe(exclusive: false);
        await using var requestDb = new FastasysDbContext(new DbContextOptionsBuilder<FastasysDbContext>(database.Options)
            .AddInterceptors(shared).Options);
        Task<int>? pending = null;
        try
        {
            await exclusive.Acquired.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            pending = ThroughPublicReleaseFilter(requestDb, submit
                ? new SignupSubmitRequestDto { Signup = NewSignup(), Language = "da" }
                : new SignupConfirmRequestDto { Token = token });
            // The filter and early action check saw an enabled release, but lock acquisition must wait.
            await shared.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            Assert.False(shared.Acquired.Task.IsCompleted);
            Assert.False(pending.IsCompleted);
        }
        finally { exclusive.Continue.TrySetResult(); }
        Assert.True(await write.WaitAsync(TimeSpan.FromSeconds(15), Ct));
        Assert.Equal(403, await pending!.WaitAsync(TimeSpan.FromSeconds(15), Ct));
        Assert.Empty(await setup.Participants.ToListAsync(Ct));
        var stored = await setup.SignupSubmissions.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(token, stored.Token);
        Assert.Null(stored.ConfirmedAt);
        Assert.Empty(await setup.SignupConfirmationMailIntents.ToListAsync(Ct));
    }

    [PostgresFact]
    public async Task SamePriceEarlierEditCannotOverwriteNewerConfirmedSignup()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await FormAsync(database.Options);
        var original = await ConfirmAsync(db, await SubmitAsync(db, NewSignup()));
        Assert.Equal(200, original.Status);
        var info = Assert.IsType<SignupInfoDto>(original.Response.Info);
        var older = NewSignup();
        older["practical"]!["fornavn"] = "Outdated";
        var newer = NewSignup();
        newer["practical"]!["fornavn"] = "Newer";
        var olderToken = await SubmitAsync(db, older, info);
        var newerToken = await SubmitAsync(db, newer, info);
        Assert.Equal(200, (await ConfirmAsync(db, newerToken, info)).Status);
        var stale = await ConfirmAsync(db, olderToken, info);
        Assert.Equal(409, stale.Status);
        Assert.Equal("signup_changed", ErrorType(stale.Response.Result.Errors));
        Assert.Null(stale.Response.Info);
        Assert.Equal("Newer", (await db.Participants.AsNoTracking().SingleAsync(Ct)).FirstName);
        Assert.Null((await db.SignupSubmissions.AsNoTracking().SingleAsync(s => s.Token == olderToken, Ct)).ConfirmedAt);
        Assert.Equal(2, await db.SignupSubmissions.CountAsync(s => s.ConfirmedAt != null, Ct));
        var fresh = await SubmitAsync(db, older, info);
        Assert.Equal(200, (await ConfirmAsync(db, fresh, info)).Status);
        Assert.Equal(409, (await ConfirmAsync(db, fresh, info)).Status);
        Assert.Equal("Outdated", (await db.Participants.AsNoTracking().SingleAsync(Ct)).FirstName);
    }

    [PostgresFact]
    public async Task EarlierReleaseReviewRequiresFreshReviewEvenIfThePriceIsUnchanged()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = await FormAsync(database.Options);
        var module = new SignupConfigModule
        {
            Key = SignupPublicRelease.Key,
            Revision = 1,
            Definition = new SignupPublicRelease(1, true, 0, Convention.Start!.Value.Year).Definition(),
        };
        db.SignupConfigModules.Add(module);
        await db.SaveChangesAsync(Ct);
        var token = await SubmitAsync(db, NewSignup());
        module.Revision++;
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        var stale = await ConfirmAsync(db, token);
        Assert.Equal(409, stale.Status);
        Assert.Equal("signup_changed", ErrorType(stale.Response.Result.Errors));
        Assert.Empty(await db.Participants.AsNoTracking().ToListAsync(Ct));
        Assert.Null((await db.SignupSubmissions.AsNoTracking().SingleAsync(Ct)).ConfirmedAt);
        Assert.Equal(200, (await ConfirmAsync(db, await SubmitAsync(db, NewSignup()))).Status);
    }

    [Fact]
    public async Task ChangedTotalRequiresAnotherReviewBeforeCreatingParticipant()
    {
        using var db = await FormAsync();
        var token = await SubmitAsync(db, NewSignup());
        var reviewed = await db.SignupSubmissions.SingleAsync(Ct);
        Assert.Equal(430m, reviewed.ReviewedTotal);
        var ticket = await db.TicketTypes.SingleAsync(ticket => ticket.Id == Partout, Ct);
        ticket.Price = 450;
        await db.SaveChangesAsync(Ct);

        var (status, response) = await ConfirmAsync(db, token);

        Assert.Equal(StatusCodes.Status409Conflict, status);
        Assert.Equal("price_changed", ErrorType(response.Result.Errors));
        Assert.Equal(480m, response.Result.Total);
        Assert.Null(response.Info);
        Assert.Empty(await db.Participants.ToListAsync(Ct));
        var stored = await db.SignupSubmissions.AsNoTracking().SingleAsync(Ct);
        Assert.Null(stored.ConfirmedAt);
        Assert.Equal(430m, stored.ReviewedTotal);

        var freshToken = await SubmitAsync(db, NewSignup());
        Assert.NotEqual(token, freshToken);
        var (confirmed, confirmedResponse) = await ConfirmAsync(db, freshToken);
        Assert.Equal(StatusCodes.Status200OK, confirmed);
        Assert.Equal(480m, confirmedResponse.Result.Total);
        Assert.Equal(1, await db.Participants.CountAsync(Ct));
    }

    [Fact]
    public async Task LegacyUnquotedSubmissionRequiresReview()
    {
        using var db = await FormAsync();
        var token = await SubmitAsync(db, NewSignup());
        var legacy = await db.SignupSubmissions.SingleAsync(Ct);
        legacy.ReviewedTotal = null;
        legacy.ReviewedPaid = null;
        await db.SaveChangesAsync(Ct);

        var (status, response) = await ConfirmAsync(db, token);

        Assert.Equal(StatusCodes.Status409Conflict, status);
        Assert.Equal("review_required", ErrorType(response.Result.Errors));
        Assert.Null(response.Info);
        Assert.Empty(await db.Participants.ToListAsync(Ct));
        Assert.Null((await db.SignupSubmissions.AsNoTracking().SingleAsync(Ct)).ConfirmedAt);
    }

    [Fact]
    public async Task ChangedPaidBalanceRequiresAnotherReviewBeforeEditingParticipant()
    {
        using var db = await FormAsync();
        await ExistingAsync(db, 5);
        var token = await SubmitAsync(db, NewSignup(), Info(5));
        var participant = await db.Participants.SingleAsync(Ct);
        participant.AmountPaid = 150;
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        var (status, response) = await ConfirmAsync(db, token, Info(5));

        Assert.Equal(StatusCodes.Status409Conflict, status);
        Assert.Equal("price_changed", ErrorType(response.Result.Errors));
        Assert.Equal(150, response.Result.Paid);
        Assert.Null(response.Info);
        Assert.Equal("Før", (await db.Participants.AsNoTracking().SingleAsync(Ct)).FirstName);
        var stored = await db.SignupSubmissions.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(100, stored.ReviewedPaid);
        Assert.Null(stored.ConfirmedAt);
    }

    // --- An edit ---

    [Fact]
    public async Task AnEdit_NeedsTheParticipantsPassword()
    {
        // The previous system's submit took the participant's number without the password
        using var db = await FormAsync();
        await ExistingAsync(db, 5);

        var (status, response) = Result(
            await Signup(db)
                .Submit(
                    new SignupSubmitRequestDto
                    {
                        Signup = NewSignup(),
                        Language = "da",
                        Info = Info(5, "654321"),
                    },
                    Ct
                )
        );

        Assert.Equal(StatusCodes.Status400BadRequest, status);
        Assert.Equal("wrong_info", ErrorType(response.Result.Errors));
        Assert.Null(response.Token);
        Assert.Empty(await db.SignupSubmissions.ToListAsync(Ct));
        Assert.Equal(1, (await db.Participants.SingleAsync(Ct)).FailedPasswordAttempts);
    }

    [Fact]
    public async Task AnEditsDryRun_ChangesNothing_AndShowsWhatTheParticipantPaid()
    {
        using var db = await FormAsync();
        await ExistingAsync(db, 5);

        var (status, response) = Result(
            await Signup(db)
                .Submit(
                    new SignupSubmitRequestDto
                    {
                        Signup = NewSignup(),
                        Language = "da",
                        Info = Info(5),
                    },
                    Ct
                )
        );

        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Equal(100, response.Result.Paid);
        Assert.Equal("Før", (await db.Participants.SingleAsync(Ct)).FirstName);
        Assert.Equal(5, (await db.SignupSubmissions.SingleAsync(Ct)).ParticipantId);
    }

    [Fact]
    public async Task ConfirmingAnEdit_ReplacesTheSignup_AndKeepsWhatTheFormCantSend()
    {
        // Agreed 2026-12-07: GRATIST Partout is the participant's entrance for entry:partout and isn't sold again; the
        // bank fee stays (the previous system: id 37); the day ticket goes. Hero availability for a category (staff's) stays.
        using var db = await FormAsync();
        await ExistingAsync(db, 5);
        db.ParticipantTickets.AddRange(
            new ParticipantTicket { ParticipantId = 5, TicketTypeId = DayTicket },
            new ParticipantTicket { ParticipantId = 5, TicketTypeId = StaffPartout },
            new ParticipantTicket { ParticipantId = 5, TicketTypeId = BankFee }
        );
        db.ScheduleSignups.Add(
            new ScheduleSignup
            {
                ParticipantId = 5,
                ScheduleId = Schedule,
                Role = RunSeatRole.GameMaster,
                Priority = 1,
            }
        );
        db.ParticipantHeroAvailability.AddRange(
            new ParticipantHeroAvailability
            {
                ParticipantId = 5,
                Date = new DateOnly(2027, 3, 26),
                Period = HeroPeriod.Evening,
            },
            new ParticipantHeroAvailability
            {
                ParticipantId = 5,
                Date = new DateOnly(2027, 3, 27),
                Period = HeroPeriod.Morning,
                CategoryId = 1,
            }
        );
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        var token = await SubmitAsync(db, NewSignup(), Info(5));

        var (status, response) = await ConfirmAsync(db, token, Info(5));

        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Equal(5, response.Info!.Id);
        Assert.Null(response.Info.Password);
        Assert.Equal(30, response.Result.Total);
        var participant = await SignupPrefill.WithSignup(db.Participants.AsNoTracking()).SingleAsync(Ct);
        Assert.Equal("Test", participant.FirstName);
        Assert.Equal(30, participant.OriginalPrice);
        Assert.True(BCrypt.Net.BCrypt.Verify("123456", participant.PasswordHash));
        Assert.Equal([StaffPartout, BankFee], participant.Tickets.Select(ticket => ticket.TicketTypeId).Order());
        var wish = Assert.Single(participant.Signups);
        Assert.Equal((RunSeatRole.Player, 1), (wish.Role, wish.Priority));
        Assert.Equal(
            [
                (new DateOnly(2027, 3, 25), HeroPeriod.Morning, (int?)null),
                (new DateOnly(2027, 3, 27), HeroPeriod.Morning, 1),
            ],
            participant
                .HeroAvailability.Select(hero => (hero.Date, hero.Period, hero.CategoryId))
                .OrderBy(hero => hero.Date)
        );
    }

    [Fact]
    public async Task AFreeloadersEdit_KeepsTheirCategory_AndChargesTheirStaffGivenTicket()
    {
        // The user, 2026-12-07: a category staff gave stays through an edit (the previous system made the Freeloader a Deltager),
        // and a kept staff-given ticket is in the breakdown, the total and the original price
        const int freeloader = 5;
        const int staffExtra = 6;
        using var db = await FormAsync();
        await ExistingAsync(db, 5);
        (await db.Participants.SingleAsync(Ct)).CategoryId = freeloader;
        db.TicketTypes.Add(
            Ticket(staffExtra, "Ekstra (personale)", 50, TicketKind.Other, partout: false, offered: false)
        );
        db.ParticipantTickets.Add(new ParticipantTicket { ParticipantId = 5, TicketTypeId = staffExtra });
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        var (_, loaded) = await LoadAsync(db, "5", "123456");
        var asDeltager = await Signup(db)
            .Submit(
                new SignupSubmitRequestDto
                {
                    Signup = NewSignup(),
                    Language = "da",
                    Info = Info(5),
                },
                Ct
            );
        var signup = NewSignup();
        signup["practical"]!["participant"] = "Freeloader";
        var (status, response) = await ConfirmAsync(db, await SubmitAsync(db, signup, Info(5)), Info(5));

        Assert.Equal("Freeloader", (string?)loaded.Signup["participant"]);
        Assert.Equal(
            """{"practical":[{"type":"option_disabled","id":"participant","value":"Deltager"}]}""",
            Result(asDeltager).Value.Result.Errors.ToJsonString()
        );
        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Equal(400 + 30 + 50, response.Result.Total);
        Assert.Contains(
            """{"key":"staff_ticket","value":"Ekstra (personale)","id":6,"price":50}""",
            response.Result.Categories["entry"]!.AsArray().Select(line => line!.ToJsonString())
        );
        var participant = await SignupPrefill.WithSignup(db.Participants.AsNoTracking()).SingleAsync(Ct);
        Assert.Equal(freeloader, participant.CategoryId);
        Assert.Equal(400 + 30 + 50, participant.OriginalPrice);
        Assert.Equal([Partout, staffExtra], participant.Tickets.Select(ticket => ticket.TicketTypeId).Order());
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, 6)]
    public async Task AnEditsToken_IsConfirmedOnlyByItsParticipant(bool withInfo, int? otherId)
    {
        using var db = await FormAsync();
        await ExistingAsync(db, 5);
        await ExistingAsync(db, 6);
        var token = await SubmitAsync(db, NewSignup(), Info(5));

        var (status, response) = await ConfirmAsync(db, token, withInfo ? Info(otherId!.Value) : null);

        Assert.Equal(StatusCodes.Status400BadRequest, status);
        Assert.Equal("wrong_info", ErrorType(response.Result.Errors));
        Assert.Null((await db.SignupSubmissions.SingleAsync(Ct)).ConfirmedAt);
    }

    [Fact]
    public async Task ANewSignupsToken_IsntConfirmedForAnExistingParticipant()
    {
        using var db = await FormAsync();
        await ExistingAsync(db, 5);
        var token = await SubmitAsync(db, NewSignup());

        var (status, response) = await ConfirmAsync(db, token, Info(5));

        Assert.Equal(StatusCodes.Status400BadRequest, status);
        Assert.Equal("wrong_info", ErrorType(response.Result.Errors));
        Assert.Equal("Før", (await db.Participants.SingleAsync(Ct)).FirstName);
    }

    // --- Load ---

    [Theory]
    [InlineData("5")]
    [InlineData("P5@Example.Invalid")]
    [InlineData(" p5@example.invalid ")]
    public async Task Load_FindsTheParticipant_ByNumberOrEmail(string id)
    {
        // The previous system: by number, else by e-mail address (MySQL compared it without case)
        using var db = await FormAsync();
        await ExistingAsync(db, 5);

        var (status, response) = await LoadAsync(db, id, "123456");

        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Equal(5, response.Id);
        Assert.Equal("Før", (string?)response.Signup["fornavn"]);
        Assert.Equal("1990-05-01", (string?)response.Signup["birthdate"]);
        Assert.Empty(response.Errors);
    }

    [Fact]
    public async Task Load_WorksWhileTheSignupIsClosed()
    {
        using var db = await FormAsync();
        await ExistingAsync(db, 5);
        (await db.SignupSettings.SingleAsync(Ct)).IsOpen = false;
        await db.SaveChangesAsync(Ct);

        var (status, _) = await LoadAsync(db, "5", "123456");

        Assert.Equal(StatusCodes.Status200OK, status);
    }

    [Theory]
    [InlineData("5", "654321")]
    [InlineData("9", "123456")]
    [InlineData("nobody@example.invalid", "123456")]
    public async Task Load_RefusesAWrongNumberOrPassword_Alike(string id, string password)
    {
        using var db = await FormAsync();
        await ExistingAsync(db, 5);

        var (status, response) = await LoadAsync(db, id, password);

        Assert.Equal(StatusCodes.Status400BadRequest, status);
        Assert.Null(response.Id);
        Assert.Empty(response.Signup);
        Assert.Equal("""[{"type":"wrong_info"}]""", response.Errors.ToJsonString());
    }

    [Fact]
    public async Task AParticipantWithoutAPassword_CantBeLoaded()
    {
        // A participant created by staff has none until "Nyt kodeord"
        using var db = await FormAsync();
        db.Participants.Add(new Participant { Id = 7, Email = "p7@example.invalid" });
        await db.SaveChangesAsync(Ct);

        var (status, _) = await LoadAsync(db, "7", "123456");

        Assert.Equal(StatusCodes.Status400BadRequest, status);
    }

    [Fact]
    public async Task OfTwoParticipantsWithOneEmail_ThePasswordsOwnerIsLoaded()
    {
        // The previous system looked the e-mail address up together with the password. The other participant's password isn't
        // counted as tried.
        using var db = await FormAsync();
        await ExistingAsync(db, 5, "111111");
        var second = await ExistingAsync(db, 6, "222222");
        second.Email = "p5@example.invalid";
        db.Participants.Update(second);
        await db.SaveChangesAsync(Ct);

        var (_, response) = await LoadAsync(db, "p5@example.invalid", "222222");

        Assert.Equal(6, response.Id);
        Assert.All(await db.Participants.ToListAsync(Ct), p => Assert.Equal(0, p.FailedPasswordAttempts));
    }

    [Fact]
    public async Task TenWrongPasswords_LockTheParticipantsPassword_For15Minutes()
    {
        using var db = await FormAsync();
        await ExistingAsync(db, 5);
        for (var i = 0; i < ParticipantPasswords.MaxFailedAttempts; i++)
        {
            await LoadAsync(db, "5", "654321");
        }

        var (lockedStatus, locked) = await LoadAsync(db, "5", "123456");
        clock.Now = OnTime.AddMinutes(15).AddSeconds(1);
        var (openStatus, _) = await LoadAsync(db, "5", "123456");

        Assert.Equal(StatusCodes.Status400BadRequest, lockedStatus);
        Assert.Equal("""[{"type":"password_locked"}]""", locked.Errors.ToJsonString());
        Assert.Equal(StatusCodes.Status200OK, openStatus);
        Assert.Equal(0, (await db.Participants.SingleAsync(Ct)).FailedPasswordAttempts);
    }

    [Fact]
    public async Task ARightPassword_StartsTheCountAgain()
    {
        using var db = await FormAsync();
        await ExistingAsync(db, 5);
        for (var i = 0; i < ParticipantPasswords.MaxFailedAttempts - 1; i++)
        {
            await LoadAsync(db, "5", "654321");
        }

        await LoadAsync(db, "5", "123456");
        var (status, _) = await LoadAsync(db, "5", "654321");

        Assert.Equal(StatusCodes.Status400BadRequest, status);
        var participant = await db.Participants.SingleAsync(Ct);
        Assert.Equal(1, participant.FailedPasswordAttempts);
        Assert.Null(participant.PasswordLockedUntil);
    }

    [Fact]
    public async Task AnAddress_IsStopped_AfterItsWrongPasswords()
    {
        // S1/S2: the previous system had no limit. Only wrong passwords count, and then no password is tried, not even the right one.
        using var db = await FormAsync();
        await ExistingAsync(db, 5);
        await ExistingAsync(db, 6);
        guard = new SignupPasswordGuard(Options.Create(new SignupClientOptions { WrongPasswordsPerHour = 2 }));

        await LoadAsync(db, "5", "123456");
        await LoadAsync(db, "5", "654321");
        await LoadAsync(db, "6", "654321");
        var (status, response) = await LoadAsync(db, "5", "123456");

        Assert.Equal(StatusCodes.Status429TooManyRequests, status);
        Assert.Equal("""[{"type":"too_many_attempts"}]""", response.Errors.ToJsonString());
    }

    [Fact]
    public async Task Load_NeedsTheNumberOrEmail_AndThePassword()
    {
        using var db = await FormAsync();

        var result = await Signup(db).Load(new SignupLoadRequestDto { Id = 5 }, Ct);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task Load_TakesTheNumberAsANumberToo()
    {
        using var db = await FormAsync();
        await ExistingAsync(db, 5);

        var (status, _) = Result(await Signup(db).Load(new SignupLoadRequestDto { Id = 5, Password = "123456" }, Ct));

        Assert.Equal(StatusCodes.Status200OK, status);
    }

    // --- The staff's "Nyt kodeord" ---

    [Fact]
    public async Task ANewPassword_ReplacesTheOldOne_AndLiftsALock()
    {
        using var db = await FormAsync();
        var participant = await ExistingAsync(db, 5);
        participant.PasswordLockedUntil = OnTime.UtcDateTime.AddMinutes(10);
        participant.FailedPasswordAttempts = 3;
        db.Participants.Update(participant);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        var result = await new ParticipantPasswordController(new ParticipantCoreTestServices(db),
            NullLogger<ParticipantPasswordController>.Instance
        ).Create(5, Ct);

        var password = Assert
            .IsType<ParticipantPasswordDto>(Assert.IsType<OkObjectResult>(result.Result).Value)
            .Password;
        Assert.Matches("^[1-9][0-9]{5}$", password);
        Assert.Equal(StatusCodes.Status400BadRequest, (await LoadAsync(db, "5", "123456")).Status);
        Assert.Equal(StatusCodes.Status200OK, (await LoadAsync(db, "5", password)).Status);
    }

    [Fact]
    public async Task ANewPassword_ForAnUnknownParticipant_IsNotFound()
    {
        using var db = await FormAsync();

        var result = await new ParticipantPasswordController(new ParticipantCoreTestServices(db),
            NullLogger<ParticipantPasswordController>.Instance
        ).Create(5, Ct);

        Assert.IsType<NotFoundObjectResult>(result.Result);
    }

    [Fact]
    public void Passwords_AreSixDigits_ThatDontStartWithZero()
    {
        // The previous system: sprintf('%06d', mt_rand(100000, 999999)); the Fastaval app needs 6 digits
        var passwords = Enumerable.Range(0, 200).Select(_ => ParticipantPasswords.Generate()).ToList();

        Assert.All(passwords, password => Assert.Matches("^[1-9][0-9]{5}$", password));
        Assert.True(passwords.Distinct().Count() > 150);
    }
}
