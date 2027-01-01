using Fastasys.ApiService.ReadProjections.Payments;
using System.Net.Http.Json;
using Fastasys.ApiService.Modules.Payments.Public;
using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Fastasys.Tests;

public sealed class PublicPaymentLinksTests(TestWebApplicationFactory factory)
    : IClassFixture<TestWebApplicationFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset Now = new(2027, 2, 15, 12, 0, 0, TimeSpan.Zero);

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Current { get; set; } = Now;

        public override DateTimeOffset GetUtcNow() => Current;
    }

    private sealed class Environment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "Fastasys.Tests";
        public string ContentRootPath { get; set; } = "/";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static PublicPaymentLinks Links(
        TimeProvider? clock = null,
        bool enabled = true,
        string environment = "Development",
        bool simulation = false,
        bool isolated = false,
        string? demoUrl = null
    ) =>
        new(
            new EphemeralDataProtectionProvider(),
            clock ?? new Clock(),
            Options.Create(
                new PublicPaymentLinkOptions
                {
                    EnableDevelopmentPreview = enabled,
                    EnableDevelopmentSimulation = simulation,
                    IsolatedTestDatabaseConfirmed = isolated,
                    DevelopmentNetsDemoUrl = demoUrl,
                }
            ),
            new Environment(environment)
        );

    private static Participant Participant() =>
        new()
        {
            Id = 42,
            FirstName = "Fictional",
            PasswordHash = "fixture-secret",
            CategoryId = ParticipantCategory.ParticipantId,
        };

    private static SignupSubmission Submission(Participant participant) =>
        new()
        {
            Id = 17,
            ParticipantId = participant.Id,
            ConfirmedAt = Now.UtcDateTime,
            ReviewedTotal = 850,
            ReviewedPaid = 500,
            Language = "en",
        };

    private static string? Issue(PublicPaymentLinks links, Participant participant, SignupSubmission submission) =>
        links.Issue(new PaymentLinkSubject(participant.Id, submission.Id, submission.ParticipantId,
            participant.PasswordHash, submission.ConfirmedAt != null, participant.IsAnnulled,
            participant.CheckedInAt != null, ParticipantCheckoutEligibility.Allows(participant.CategoryId, [])));

    private static PublicPaymentsController Controller(FastasysDbContext db, PublicPaymentLinks links) => new(new ParticipantCheckoutFacts(db,
        ParticipantModuleTestServices.Resolve<IPaymentPriceFacts>(db),
        ParticipantModuleTestServices.Resolve<IParticipantTicketFacts>(db), new Clock()), links);

    private static string Token(PublicPaymentLinks links, Participant participant, SignupSubmission submission)
    {
        var path = Issue(links, participant, submission);
        Assert.NotNull(path);
        Assert.StartsWith("/payment#token=", path);
        return Uri.UnescapeDataString(path["/payment#token=".Length..]);
    }

    [Theory]
    [InlineData(ParticipantCategory.ParticipantId, true, TicketKind.Entrance)]
    [InlineData(ParticipantCategory.ParentId, true, TicketKind.Parent)]
    [InlineData(ParticipantCategory.JuniorId, true, TicketKind.Junior)]
    [InlineData(ParticipantCategory.JuniorId, true, TicketKind.Junior, TicketKind.Sleeping)]
    [InlineData(ParticipantCategory.JuniorId, false, TicketKind.JuniorReserve, TicketKind.Sleeping)]
    [InlineData(ParticipantCategory.JuniorId, false, TicketKind.Junior, TicketKind.JuniorReserve)]
    [InlineData(ParticipantCategory.JuniorId, false, TicketKind.Junior, TicketKind.Junior)]
    [InlineData(ParticipantCategory.JuniorId, false, TicketKind.Entrance)]
    [InlineData(ParticipantCategory.ParticipantId, false, TicketKind.Junior)]
    [InlineData(ParticipantCategory.ParticipantId, false, TicketKind.JuniorReserve)]
    public void CheckoutEligibilityRequiresAnAcceptedJuniorTicketAndNeverAllowsReserve(int category, bool expected, params TicketKind[] kinds)
    {
        Assert.Equal(expected, ParticipantCheckoutEligibility.Allows(category, kinds));
        var participant = Participant();
        participant.CategoryId = category;
        var submission = Submission(participant);
        var issued = Links().Issue(new PaymentLinkSubject(participant.Id, submission.Id, submission.ParticipantId,
            participant.PasswordHash, true, false, false, ParticipantCheckoutEligibility.Allows(category, kinds)));
        Assert.Equal(expected, issued is not null);
    }

    [Fact]
    public void RequiresExplicitDevelopmentConfigurationAndConfirmedOwner()
    {
        var participant = Participant();
        var submission = Submission(participant);
        Assert.Null(Issue(Links(enabled: false), participant, submission));
        Assert.Null(Issue(Links(environment: Environments.Production), participant, submission));
        var links = Links();
        Assert.Null(links.Read("42"));
        Assert.Null(links.Read(submission.Token));
        submission.ConfirmedAt = null;
        Assert.Null(Issue(links, participant, submission));
        submission.ConfirmedAt = Now.UtcDateTime;
        submission.ParticipantId++;
        Assert.Null(Issue(links, participant, submission));
    }

    [Fact]
    public void TokenIsPurposeBoundTamperResistantAndRevocable()
    {
        var clock = new Clock();
        var links = Links(clock);
        var participant = Participant();
        var submission = Submission(participant);
        var token = Token(links, participant, submission);
        var ticket = Assert.IsType<PublicPaymentLinks.Ticket>(links.Read(token));
        Assert.True(links.Matches(ticket, participant, submission));
        Assert.Null(links.Read((token[0] == 'A' ? "B" : "A") + token[1..]));
        Assert.Null(Links(clock).Read(token));
        participant.PasswordHash = "changed";
        Assert.False(links.Matches(ticket, participant, submission));
        participant.PasswordHash = "fixture-secret";
        participant.IsAnnulled = true;
        Assert.False(links.Matches(ticket, participant, submission));
        participant.IsAnnulled = false;
        participant.CheckedInAt = Now.UtcDateTime;
        Assert.False(links.Matches(ticket, participant, submission));
        clock.Current = Now.AddDays(7);
        Assert.Null(links.Read(token));
    }

    [Fact]
    public void HostedLinkSurvivesPersistentKeyRestartAndDoesNotTreatProviderSelectionAsAuthorization()
    {
        var clock = new Clock();
        var participant = Participant();
        var submission = Submission(participant);
        var directory = Directory.CreateTempSubdirectory("fastasys-payment-link-");
        try
        {
            PublicPaymentLinks Instance(int days = 365, bool isolated = true, string environment = "Development")
                => new(DataProtectionProvider.Create(directory, settings => settings.SetApplicationName("fastasys-link-test")),
                    clock, Options.Create(new PublicPaymentLinkOptions
                    {
                        EnableHostedParticipantLinks = true,
                        IsolatedTestDatabaseConfirmed = isolated,
                        HostedLinkLifetimeDays = days
                    }), new Environment(environment));

            var original = Instance();
            var token = Token(original, participant, submission);
            clock.Current = Now.AddDays(30); // Beyond the old seven-day preview lifetime.
            var restarted = Instance();
            var ticket = Assert.IsType<PublicPaymentLinks.Ticket>(restarted.Read(token));
            Assert.True(ticket.Hosted);
            Assert.True(restarted.Matches(ticket, participant, submission));
            // No provider/account is baked into the capability: selection occurs on the server.
            Assert.Equal(participant.Id, ticket.ParticipantId);
            Assert.Equal(submission.Id, ticket.SubmissionId);
            Assert.Null(Instance(isolated: false).Read(token));
            Assert.Null(Instance(environment: Environments.Production).Read(token));
            Assert.Null(Instance(days: 731).Read(token));

            // A superseding signup or password revokes the old authorization, not the underlying payment history.
            submission.Id++;
            Assert.False(restarted.Matches(ticket, participant, submission));
            submission.Id--;
            participant.PasswordHash = "changed";
            Assert.False(restarted.Matches(ticket, participant, submission));
            participant.PasswordHash = "fixture-secret";

            clock.Current = Now.AddDays(365);
            Assert.Null(restarted.Read(token));
            var renewed = Token(restarted, participant, submission);
            Assert.NotNull(restarted.Read(renewed));
            Assert.Null(restarted.Read(token));
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void PreviewTokenCannotBecomeAHostedToken()
    {
        var keys = new EphemeralDataProtectionProvider();
        var clock = new Clock();
        var participant = Participant();
        var submission = Submission(participant);
        var old = new PublicPaymentLinks(keys, clock, Options.Create(new PublicPaymentLinkOptions
        {
            EnableDevelopmentPreview = true,
        }), new Environment("Development"));
        var token = Token(old, participant, submission);
        var upgraded = new PublicPaymentLinks(keys, clock, Options.Create(new PublicPaymentLinkOptions
        {
            EnableDevelopmentPreview = true,
            EnableDevelopmentSimulation = true,
            EnableHostedParticipantLinks = true,
            IsolatedTestDatabaseConfirmed = true,
        }), new Environment("Development"));
        Assert.False(Assert.IsType<PublicPaymentLinks.Ticket>(upgraded.Read(token)).Hosted);
        Assert.True(Assert.IsType<PublicPaymentLinks.Ticket>(upgraded.Read(Token(upgraded, participant, submission))).Hosted);
        Assert.False(upgraded.IsSimulationEnabled);
    }

    [Fact]
    public async Task IsolatedPreviewReadsCurrentLedgerAndNeverCreatesPayments()
    {
        await using var db = new FastasysDbContext(
            new DbContextOptionsBuilder<FastasysDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options
        );
        await db.Database.EnsureCreatedAsync(Ct);
        var participant = Participant();
        participant.AmountPaid = 500;
        var submission = Submission(participant);
        db.AddRange(
            participant,
            submission,
            new ParticipantTicket
            {
                Participant = participant,
                TicketType = new TicketType
                {
                    Name = "Fictional entry",
                    Price = 850,
                    Kind = TicketKind.Entrance,
                },
            }
        );
        await db.SaveChangesAsync(Ct);
        var links = Links();
        var token = Token(links, participant, submission);
        var controller = Controller(db, links);
        var result = (await controller.Preview(new PublicPaymentRequest(token), Ct)).Result;
        var preview = Assert.IsType<PublicPaymentPreview>(Assert.IsType<OkObjectResult>(result).Value);
        Assert.Equal(350, preview.Amount);
        Assert.False(preview.CanPay);
        Assert.Equal("unavailable", preview.Status);

        var start = Assert.IsType<ObjectResult>((await controller.Start(new PublicPaymentRequest(token), Ct)).Result);
        Assert.Equal(503, start.StatusCode);
        Assert.Null(Assert.IsType<PublicPaymentStart>(start.Value).CheckoutUrl);
        Assert.False(await db.Payments.AnyAsync(Ct));

        participant.AmountPaid = 850;
        await db.SaveChangesAsync(Ct);
        result = (await controller.Preview(new PublicPaymentRequest(token), Ct)).Result;
        Assert.Equal(
            "settled",
            Assert.IsType<PublicPaymentPreview>(Assert.IsType<OkObjectResult>(result).Value).Status
        );

        // A subsequent confirmed signup invalidates the first signup's bearer capability.
        db.SignupSubmissions.Add(
            new SignupSubmission
            {
                ParticipantId = participant.Id,
                ConfirmedAt = Now.AddMinutes(1).UtcDateTime,
                Token = new string('A', SignupSubmission.TokenLength),
                Language = "en",
            }
        );
        await db.SaveChangesAsync(Ct);
        result = (await controller.Preview(new PublicPaymentRequest(token), Ct)).Result;
        Assert.Null(Assert.IsType<PublicPaymentPreview>(Assert.IsType<OkObjectResult>(result).Value).Amount);
    }

    [Theory]
    [InlineData("Development", true, true, true)]
    [InlineData("Development", true, false, false)]
    [InlineData("Development", false, true, false)]
    [InlineData("Production", true, true, false)]
    public void SimulationRequiresAllIsolatedDevelopmentSwitches(
        string environment,
        bool simulated,
        bool isolated,
        bool expected
    )
    {
        var links = Links(environment: environment, simulation: simulated, isolated: isolated);
        Assert.Equal(expected, links.IsSimulationEnabled);
    }

    [Theory]
    [InlineData("https://test.checkout.dibspayment.eu/hostedpaymentpage/?pid=fixture", true)]
    [InlineData("https://checkout.dibspayment.eu/hostedpaymentpage/?pid=fixture", false)]
    [InlineData("https://test.checkout.dibspayment.eu.invalid/hostedpaymentpage/?pid=fixture", false)]
    [InlineData("https://user@test.checkout.dibspayment.eu/hostedpaymentpage/?pid=fixture", false)]
    [InlineData("http://test.checkout.dibspayment.eu/hostedpaymentpage/?pid=fixture", false)]
    [InlineData("https://test.checkout.dibspayment.eu/other/?pid=fixture", false)]
    public void SimulationOnlyOffersTheExplicitNetsTestHost(string url, bool accepted)
    {
        var links = Links(simulation: true, isolated: true, demoUrl: url);
        Assert.Equal(accepted ? url : null, links.DevelopmentDemoUrl);
    }

    [Fact]
    public async Task SimulationRevalidatesCapabilityAndDoesNotMutateLedger()
    {
        await using var db = new FastasysDbContext(
            new DbContextOptionsBuilder<FastasysDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options
        );
        await db.Database.EnsureCreatedAsync(Ct);
        var participant = Participant();
        participant.AmountPaid = 500;
        var submission = Submission(participant);
        db.AddRange(
            participant,
            submission,
            new ParticipantTicket
            {
                Participant = participant,
                TicketType = new TicketType
                {
                    Name = "Festival Partout billet",
                    Price = 600,
                    Kind = TicketKind.Entrance,
                },
            },
            new ParticipantTicket
            {
                Participant = participant,
                TicketType = new TicketType { Name = "Overnatning alle dage", Price = 250, Kind = TicketKind.Sleeping },
            }
        );
        await db.SaveChangesAsync(Ct);
        const string url = "https://test.checkout.dibspayment.eu/hostedpaymentpage/?pid=fixture";
        var links = Links(simulation: true, isolated: true, demoUrl: url);
        var controller = Controller(db, links);
        var request = new PublicPaymentRequest(Token(links, participant, submission));
        var preview = Assert.IsType<PublicPaymentPreview>(
            Assert.IsType<OkObjectResult>((await controller.Preview(request, Ct)).Result).Value
        );
        Assert.Equal("ready", preview.Status);
        Assert.True(preview.CanPay);
        Assert.True(preview.Simulation);
        Assert.Equal(350, preview.Amount);
        Assert.Equal(850, preview.Summary!.Total);
        Assert.Equal(500, preview.Summary.Paid);
        Assert.Equal([new PublicPaymentLine("Festival Partout billet", 600), new PublicPaymentLine("Overnatning alle dage", 250)], preview.Summary.Lines);
        for (var i = 0; i < 2; i++)
        {
            var start = Assert.IsType<PublicPaymentStart>(
                Assert.IsType<OkObjectResult>((await controller.Start(request, Ct)).Result).Value
            );
            Assert.Equal("ready", start.Status);
            Assert.Equal(url, start.CheckoutUrl);
            Assert.True(start.Simulation);
            Assert.Equal(350, start.Amount);
            Assert.Equal(preview.Summary.Lines, start.Summary!.Lines);
        }
        Assert.False(await db.Payments.AnyAsync(Ct));
        Assert.Equal(500, participant.AmountPaid);
        participant.IsAnnulled = true;
        await db.SaveChangesAsync(Ct);
        var revoked = Assert.IsType<ObjectResult>((await controller.Start(request, Ct)).Result);
        Assert.Equal(503, revoked.StatusCode);
    }

    [Fact]
    public async Task AnonymousPublicEndpointDoesNotRevealDataOrStartPaymentByDefault()
    {
        using var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/api/public/payments/preview",
            new { token = "anything" },
            Ct
        );
        response.EnsureSuccessStatusCode();
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(
            new PublicPaymentPreview("unavailable", null),
            await response.Content.ReadFromJsonAsync<PublicPaymentPreview>(cancellationToken: Ct)
        );
        using var start = await client.PostAsJsonAsync("/api/public/payments/start", new { token = "anything" }, Ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, start.StatusCode);
        using var extra = await client.PostAsJsonAsync(
            "/api/public/payments/preview",
            new
            {
                token = "anything",
                participantId = 42,
                amount = 0,
            },
            Ct
        );
        Assert.Equal(HttpStatusCode.BadRequest, extra.StatusCode);
    }
}
