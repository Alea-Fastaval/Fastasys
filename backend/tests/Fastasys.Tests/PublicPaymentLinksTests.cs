using System.Net.Http.Json;
using Fastasys.ApiService.Controllers;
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

    private static string Token(PublicPaymentLinks links, Participant participant, SignupSubmission submission)
    {
        var path = links.Issue(participant, submission);
        Assert.NotNull(path);
        Assert.StartsWith("/payment#token=", path);
        return Uri.UnescapeDataString(path["/payment#token=".Length..]);
    }

    [Fact]
    public void RequiresExplicitDevelopmentConfigurationAndConfirmedOwner()
    {
        var participant = Participant();
        var submission = Submission(participant);
        Assert.Null(Links(enabled: false).Issue(participant, submission));
        Assert.Null(Links(environment: Environments.Production).Issue(participant, submission));
        var links = Links();
        Assert.Null(links.Read("42"));
        Assert.Null(links.Read(submission.Token));
        submission.ConfirmedAt = null;
        Assert.Null(links.Issue(participant, submission));
        submission.ConfirmedAt = Now.UtcDateTime;
        submission.ParticipantId++;
        Assert.Null(links.Issue(participant, submission));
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
        var controller = new PublicPaymentsController(db, links);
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
                    Name = "Fictional entry",
                    Price = 850,
                    Kind = TicketKind.Entrance,
                },
            }
        );
        await db.SaveChangesAsync(Ct);
        const string url = "https://test.checkout.dibspayment.eu/hostedpaymentpage/?pid=fixture";
        var links = Links(simulation: true, isolated: true, demoUrl: url);
        var controller = new PublicPaymentsController(db, links);
        var request = new PublicPaymentRequest(Token(links, participant, submission));
        var preview = Assert.IsType<PublicPaymentPreview>(
            Assert.IsType<OkObjectResult>((await controller.Preview(request, Ct)).Result).Value
        );
        Assert.Equal(new PublicPaymentPreview("ready", 350, CanPay: true, Simulation: true), preview);
        for (var i = 0; i < 2; i++)
        {
            var start = Assert.IsType<PublicPaymentStart>(
                Assert.IsType<OkObjectResult>((await controller.Start(request, Ct)).Result).Value
            );
            Assert.Equal(new PublicPaymentStart("ready", url, Simulation: true, Amount: 350), start);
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
