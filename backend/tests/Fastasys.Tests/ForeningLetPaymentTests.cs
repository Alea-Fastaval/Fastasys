using Fastasys.ApiService.Modules.Signup.Contracts;
using Fastasys.ApiService.Modules.Signup.Forms;
using Fastasys.ApiService.Modules.Signup.Public;
using Fastasys.ApiService.Workflows.Signup;
using Fastasys.Modules.Signup.Persistence;
using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.ApiService.Modules.Payments.Public;
using Fastasys.ApiService.Workflows.Payments;
using Fastasys.ApiService.Modules.Signup.Confirmation;
using Fastasys.ApiService.Modules.Communications.Notifications;
using CommunicationsDbContext = Fastasys.Modules.Communications.Persistence.CommunicationsDbContext;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.AspNetCore.DataProtection;
using PaymentsDbContext = Fastasys.Modules.Payments.Persistence.PaymentsDbContext;
using Fastasys.Modules.Outlets.Persistence;
using Fastasys.Persistence;
using Fastasys.Tests.testHelpers;
using Microsoft.AspNetCore.Hosting;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Fastasys.ApiService.Modules.Payments.Hosted;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Hosting;

namespace Fastasys.Tests;

public sealed partial class ForeningLetPaymentTests
{
    private const int PilotParticipantId = 123;
    private const string Create = "/api/payments/create";
    private const string CheckoutUrl = "https://foreninglet.dk/main/apiredirectcreditcardwindow/test-only";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 13, 30, 0, TimeSpan.Zero);

    private sealed class TestClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class ScriptedHandler : HttpMessageHandler
    {
        public Queue<Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>> Steps { get; } = new();
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Assert.Equal("https", request.RequestUri!.Scheme);
            Assert.Equal("foreninglet.dk", request.RequestUri.Host);
            Assert.Equal("Basic", request.Headers.Authorization?.Scheme);
            Assert.Equal("fixture-user:fixture-password",
                Encoding.UTF8.GetString(Convert.FromBase64String(request.Headers.Authorization!.Parameter!)));
            Assert.Contains(request.Headers.Accept, header => header.MediaType == "application/json");
            Assert.True(Steps.TryDequeue(out var next), $"Unexpected provider request {request.Method} {request.RequestUri.AbsolutePath}");
            return next(request, cancellationToken);
        }

        public void Respond(HttpMethod method, string path, HttpStatusCode status, string json)
        {
            Steps.Enqueue((request, _) =>
            {
                Assert.Equal(method, request.Method);
                Assert.Equal(path, request.RequestUri!.PathAndQuery);
                return Task.FromResult(Json(status, json));
            });
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static ForeningLetPaymentProvider Provider(ScriptedHandler handler, bool configured = true) => new(
        new HttpClient(handler),
        Options.Create(new ForeningLetPaymentOptions
        {
            ApiUsername = configured ? "fixture-user" : "",
            ApiPassword = "fixture-password",
            ActivityId = 345,
            AccountReference = "fixture-association"
        }),
        new TestClock()
    );

    private sealed class ReceiptTransport(bool succeeds = true) : IImmediateMailTransport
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
            return Task.FromResult(succeeds);
        }
    }

    private static WebApplicationFactory<Program> Host(
        TestWebApplicationFactory factory, ScriptedHandler handler, bool enabled = true, bool isolated = true, bool configured = true,
        string? connectionString = null, string environment = "Testing", bool useContact = false, string activeProvider = "ForeningLet", bool participantCheckout = false, bool productionApproved = false, bool verifiedReconciliation = false,
        string receiptMode = "disabled", ReceiptTransport? receiptTransport = null
    )
    {
        var dbName = Guid.NewGuid().ToString();
        return factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<DbContextOptions<FastasysDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<FastasysDbContext>>();
            services.AddDbContext<FastasysDbContext>(options =>
            {
                if (connectionString is null) options.UseInMemoryDatabase(dbName);
                else options.UseNpgsql(connectionString);
            });
            services.RemoveAll<DbContextOptions<OutletsDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<OutletsDbContext>>();
            services.AddDbContext<OutletsDbContext>(options =>
            {
                if (connectionString is null) options.UseInMemoryDatabase(dbName + "_outlets");
                else ModuleDbContexts.ConfigurePostgres(options, connectionString, OutletsDbContext.HistoryTable);
            });
            services.RemoveAll<DbContextOptions<PaymentsDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<PaymentsDbContext>>();
            services.AddDbContext<PaymentsDbContext>(options =>
            {
                if (connectionString is null) options.UseInMemoryDatabase(dbName + "_payments");
                else ModuleDbContexts.ConfigurePostgres(options, connectionString, PaymentsDbContext.HistoryTable);
            });
            services.RemoveAll<IHostedPaymentProvider>();
            services.AddSingleton<IHostedPaymentProvider>(Provider(handler, configured));
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(new TestClock());
            if (participantCheckout)
            {
                services.RemoveAll<IHostedService>();
                services.PostConfigure<ParticipantCheckoutOptions>(options =>
                {
                    options.Enabled = true;
                    options.ProductionApproved = productionApproved;
                    options.EnableVerifiedReconciliation = verifiedReconciliation;
                });
            }
            if (receiptTransport is not null)
            {
                services.RemoveAll<DbContextOptions<CommunicationsDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<CommunicationsDbContext>>();
                services.AddDbContext<CommunicationsDbContext>(options =>
                {
                    if (connectionString is null) options.UseInMemoryDatabase(dbName + "_communications");
                    else ModuleDbContexts.ConfigurePostgres(options, connectionString, CommunicationsDbContext.HistoryTable);
                });
                services.RemoveAll<IImmediateMailTransport>();
                services.AddSingleton<IImmediateMailTransport>(receiptTransport);
                services.PostConfigure<SignupConfirmationMailOptions>(options =>
                {
                    options.DispatchEnabled = receiptMode is not ("held" or "disabled");
                    options.RecordOutbox = receiptMode == "held";
                    options.ProductionApproved = true;
                    options.PublicBaseUrl = "https://fastasys.example.invalid";
                    options.RegistrationUrl = "https://festival.example.invalid/signup";
                    options.ContactEmail = "info@example.invalid";
                });
            }
            services.PostConfigure<OnlinePaymentPilotOptions>(options =>
            {
                options.Enabled = enabled;
                options.IsolatedTestAccountConfirmed = isolated;
                options.TestParticipantId = PilotParticipantId;
                options.UseParticipantContact = useContact;
                options.ActiveProvider = activeProvider;
            });
        });
        });
    }

    private static async Task<HttpClient> Client(WebApplicationFactory<Program> host, bool admin = true)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        await db.Database.EnsureCreatedAsync(Ct);
        var username = Guid.NewGuid().ToString("N");
        var user = new User
        {
            Username = username,
            PasswordHash = TestHelper.GetSeedPasswordHash("fixture-password"),
            IsActive = true,
        };
        var roleName = admin ? "Admin" : "Non-admin";
        var role = await db.Roles.FirstOrDefaultAsync(r => r.Name == roleName, Ct) ?? new Role { Name = roleName };
        user.UserRoles.Add(new UserRole { Role = role });
        db.Users.Add(user);
        await db.SaveChangesAsync(Ct);
        var login = await scope.ServiceProvider.GetRequiredService<IAuthService>().LoginAsync(new(username, "fixture-password"));
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.Token);
        return client;
    }

    private static async Task Seed(WebApplicationFactory<Program> host, int ticketPrice = 650)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        var participant = new Participant
        {
            Id = PilotParticipantId,
            FirstName = "Testname",
            LastName = "Notexported",
            Email = "notexported@example.invalid",
            PhoneNumber = "+4512345678",
            AmountPaid = 50
        };
        var ticket = new TicketType { Name = "Synthetic", Kind = TicketKind.Entrance, Price = ticketPrice, Day = new DateOnly(2027, 3, 24) };
        db.ParticipantTickets.Add(new ParticipantTicket { Participant = participant, TicketType = ticket });
        await db.SaveChangesAsync(Ct);
    }

    [PostgresTheory]
    [InlineData(false, true, true, "Testing")]
    [InlineData(true, false, true, "Testing")]
    [InlineData(true, true, false, "Testing")]
    [InlineData(true, true, true, "Production")]
    public async Task DisabledOrIncompleteConfigurationOrProductionCallsNoProvider(bool enabled, bool isolated, bool configured, string environment)
    {
        var handler = new ScriptedHandler();
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var factory = new TestWebApplicationFactory();
        await using var host = Host(factory, handler, enabled, isolated, configured, connectionString: database.ConnectionString, environment: environment);
        Assert.Equal(environment, host.Services.GetRequiredService<IHostEnvironment>().EnvironmentName);
        using var client = await Client(host);
        using var result = await client.PostAsJsonAsync(Create, new CreatePaymentRequestDto(PilotParticipantId), Ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, result.StatusCode);
        using var status = await client.GetAsync("/api/payments/locally-synthetic/status", Ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, status.StatusCode);
        Assert.Equal(0, handler.Calls);
    }

    [PostgresFact]
    public async Task PilotRequiresAdminAndDoesNotExposeOtherParticipants()
    {
        var handler = new ScriptedHandler();
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var factory = new TestWebApplicationFactory();
        await using var host = Host(factory, handler, connectionString: database.ConnectionString);
        using var anon = host.CreateClient();
        using var other = await Client(host, admin: false);
        using var admin = await Client(host);

        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsJsonAsync(Create, new CreatePaymentRequestDto(PilotParticipantId), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync(Create, new CreatePaymentRequestDto(PilotParticipantId), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync(Create, new CreatePaymentRequestDto(999), Ct)).StatusCode);
        // A signed token must not retain this privileged pilot after the account loses its role.
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        var assignment = await db.UserRoles.SingleAsync(row => row.Role.Name == "Admin", Ct);
        db.UserRoles.Remove(assignment);
        await db.SaveChangesAsync(Ct);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync(Create, new CreatePaymentRequestDto(PilotParticipantId), Ct)).StatusCode);
        Assert.Equal(0, handler.Calls);
    }

    [PostgresFact]
    public async Task FractionalCanonicalBalanceRequiresReviewWithoutCreatingAnInvoice()
    {
        var handler = new ScriptedHandler();
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var factory = new TestWebApplicationFactory();
        await using var host = Host(factory, handler, connectionString: database.ConnectionString);
        using var admin = await Client(host);
        await Seed(host, ticketPrice: 400);

        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        db.ParticipantFoods.Add(new ParticipantFood
        {
            ParticipantId = PilotParticipantId,
            FoodType = new FoodType { Name = "Synthetic food", Price = 0.50m },
            Date = new DateTime(2027, 3, 24, 0, 0, 0, DateTimeKind.Utc),
            Quantity = 1,
        });
        await db.SaveChangesAsync(Ct);

        using var result = await admin.PostAsJsonAsync(Create, new CreatePaymentRequestDto(PilotParticipantId), Ct);
        Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
        var body = await result.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("unsupportedBalance", body.GetProperty("reason").GetString());
        Assert.Empty(await db.Payments.ToListAsync(Ct));
        Assert.Equal(0, handler.Calls);
    }

    [PostgresFact]
    public async Task CreateUsesServerBalanceAndReusesInvoiceThenShowsEvidenceWithoutPosting()
    {
        var handler = new ScriptedHandler();
        string? reference = null;
        handler.Steps.Enqueue(async (request, ct) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("/api/member?version=1", request.RequestUri!.PathAndQuery);
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var member = json.RootElement.GetProperty("member");
            Assert.Equal(2, member.EnumerateObject().Count());
            var label = member.GetProperty("first_name").GetString();
            Assert.StartsWith($"Fastasys {PilotParticipantId} FS-", label);
            reference = label![$"Fastasys {PilotParticipantId} ".Length..];
            Assert.Equal(345, member.GetProperty("activity_ids")[0].GetInt32());
            Assert.DoesNotContain("notexported", json.RootElement.GetRawText(), StringComparison.OrdinalIgnoreCase);
            return Json(HttpStatusCode.Created, """{"member":{"id":987,"display_id":42}}""");
        });
        handler.Steps.Enqueue(async (request, ct) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("/api/invoice?version=1", request.RequestUri!.PathAndQuery);
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var invoice = json.RootElement.GetProperty("invoice");
            Assert.Equal(987, invoice.GetProperty("member_id").GetInt64());
            Assert.Equal(600m, invoice.GetProperty("amount").GetDecimal());
            Assert.Equal($"Fastaval tilmelding {reference}", invoice.GetProperty("description").GetString());
            return Json(HttpStatusCode.Created, JsonSerializer.Serialize(new
            {
                invoice = new { id = 321, text = $"Fastaval tilmelding {reference}", total_amount = 600, credit_card_payment_url = CheckoutUrl }
            }));
        });

        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var factory = new TestWebApplicationFactory();
        await using var host = Host(factory, handler, connectionString: database.ConnectionString);
        using var client = await Client(host);
        await Seed(host);

        // A caller-supplied amount (legacy parameter) cannot alter the server-calculated signup balance.
        using var first = await client.PostAsJsonAsync(Create, new { participantId = PilotParticipantId, amount = 1 }, Ct);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.True(first.Headers.CacheControl?.NoStore);
        var checkout = await first.Content.ReadFromJsonAsync<HostedPaymentResponse>(Ct);
        Assert.NotNull(checkout);
        Assert.Equal(reference, checkout.TransactionId);
        Assert.Equal("Pending", checkout.Status);
        Assert.Equal(600m, checkout.Amount);
        Assert.Equal(CheckoutUrl, checkout.CheckoutUrl);
        Assert.Equal(2, handler.Calls);

        const string history = "/api/payments/startdate/2026-12-26/enddate/2026-12-26?version=1";
        handler.Respond(HttpMethod.Get, history, HttpStatusCode.OK, "[]");
        handler.Respond(HttpMethod.Get, "/api/invoice/id/321?version=1", HttpStatusCode.OK,
            JsonSerializer.Serialize(new { id = 321, text = $"Fastaval tilmelding {reference}", total_amount = 600, credit_card_payment_url = CheckoutUrl }));

        using var repeat = await client.PostAsJsonAsync(Create, new CreatePaymentRequestDto(PilotParticipantId), Ct);
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        Assert.Equal(checkout, await repeat.Content.ReadFromJsonAsync<HostedPaymentResponse>(Ct));
        Assert.Equal(4, handler.Calls);

        handler.Respond(HttpMethod.Get, history, HttpStatusCode.OK,
            """[{"MemberId":987,"InvoiceId":"321","Date":"2026-12-26","Debit":0,"Credit":600,"Type":"Payment"}]""");

        using var status = await client.GetAsync($"/api/payments/{checkout.TransactionId}/status", Ct);
        Assert.Equal(HttpStatusCode.OK, status.StatusCode);
        var evidence = await status.Content.ReadFromJsonAsync<PaymentStatusResponse>(Ct);
        Assert.Equal(new PaymentStatusResponse(checkout.TransactionId, "Pending", 600m, "ExactPaymentObserved", false), evidence);

        handler.Respond(HttpMethod.Get, history, HttpStatusCode.OK,
            """[{"MemberId":987,"InvoiceId":"321","Date":"2026-12-26","Debit":0,"Credit":600,"Type":"Payment"}]""");
        Assert.Equal(HttpStatusCode.Conflict,
            (await client.PostAsJsonAsync(Create, new CreatePaymentRequestDto(PilotParticipantId), Ct)).StatusCode);

        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        var payment = Assert.Single(await db.Payments.ToListAsync(Ct));
        Assert.Equal(PaymentStatus.Pending, payment.Status);
        Assert.Equal("ForeningLet", payment.PaymentProvider);
        Assert.Equal("fixture-association", payment.ProviderAccountReference);
        Assert.Equal("987", payment.ProviderMemberId);
        Assert.Equal("321", payment.ProviderInvoiceId);
        Assert.Null(payment.CompletedAt);
        Assert.Equal(50, (await db.Participants.SingleAsync(Ct)).AmountPaid);
        using var anonymous = host.CreateClient();
        using var callback = await anonymous.PostAsJsonAsync("/api/payments/callback",
            new { transactionId = checkout.TransactionId, status = "completed" }, Ct);
        Assert.Equal(HttpStatusCode.NotFound, callback.StatusCode);
        Assert.Equal(6, handler.Calls);
        Assert.Empty(handler.Steps);
    }

    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AmbiguousWritePreservesReservationAndNeverRetries(bool invoiceWasAttempted)
    {
        var handler = new ScriptedHandler();
        if (invoiceWasAttempted)
            handler.Respond(HttpMethod.Post, "/api/member?version=1", HttpStatusCode.Created, """{"member":{"id":987}}""");
        handler.Steps.Enqueue((_, _) => throw new HttpRequestException("Response was lost"));

        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var factory = new TestWebApplicationFactory();
        await using var host = Host(factory, handler, connectionString: database.ConnectionString);
        using var client = await Client(host);
        await Seed(host);

        using var first = await client.PostAsJsonAsync(Create, new CreatePaymentRequestDto(PilotParticipantId), Ct);
        Assert.Equal(HttpStatusCode.Conflict, first.StatusCode);
        using var body = JsonDocument.Parse(await first.Content.ReadAsStringAsync(Ct));
        Assert.Equal("providerCreationUncertain", body.RootElement.GetProperty("reason").GetString());
        var reference = body.RootElement.GetProperty("transactionId").GetString();
        var expectedCalls = handler.Calls;
        Assert.Equal(invoiceWasAttempted ? 2 : 1, expectedCalls);

        using var second = await client.PostAsJsonAsync(Create, new CreatePaymentRequestDto(PilotParticipantId), Ct);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal(expectedCalls, handler.Calls);
        using var status = await client.GetAsync($"/api/payments/{reference}/status", Ct);
        Assert.Equal(HttpStatusCode.OK, status.StatusCode);
        Assert.Equal("ManualReviewRequired", (await status.Content.ReadFromJsonAsync<PaymentStatusResponse>(Ct))!.Evidence);

        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        var payment = Assert.Single(await db.Payments.ToListAsync(Ct));
        Assert.Equal(reference, payment.TransactionId);
        Assert.Equal(invoiceWasAttempted ? "987" : null, payment.ProviderMemberId);
        Assert.Null(payment.ProviderInvoiceId);
        Assert.Null(payment.CompletedAt);
        Assert.Equal(50, (await db.Participants.SingleAsync(Ct)).AmountPaid);
    }

    [PostgresTheory]
    [InlineData("different-fixture-association", 600, "providerAccountChanged")]
    [InlineData("fixture-association", 601, "balanceChanged")]
    public async Task ChangedAccountOrBalanceDoesNotResumeAnExistingInvoice(string account, int amount, string reason)
    {
        var handler = new ScriptedHandler();
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var factory = new TestWebApplicationFactory();
        await using var host = Host(factory, handler, connectionString: database.ConnectionString);
        using var client = await Client(host);
        await Seed(host);
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            db.Payments.Add(new Payment
            {
                ParticipantId = PilotParticipantId,
                PaymentProvider = "ForeningLet",
                ProviderAccountReference = account,
                ProviderMemberId = "987",
                ProviderInvoiceId = "321",
                TransactionId = "FS-fixture",
                Amount = amount,
            });
            await db.SaveChangesAsync(Ct);
        }

        using var response = await client.PostAsJsonAsync(Create, new CreatePaymentRequestDto(PilotParticipantId), Ct);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal(reason, body.RootElement.GetProperty("reason").GetString());
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task InvoiceMismatchAndUnavailableResponsesAreNotAccepted()
    {
        var handler = new ScriptedHandler();
        handler.Respond(HttpMethod.Post, "/api/invoice?version=1", HttpStatusCode.Created,
            JsonSerializer.Serialize(new { invoice = new { id = 321, text = "Fastaval tilmelding test", total_amount = 601, credit_card_payment_url = CheckoutUrl } }));
        handler.Respond(HttpMethod.Get, "/api/invoice/id/321?version=1", HttpStatusCode.OK,
            JsonSerializer.Serialize(new { id = 321, text = "An unrelated invoice", total_amount = 600, credit_card_payment_url = CheckoutUrl }));
        handler.Respond(HttpMethod.Post, "/api/invoice?version=1", HttpStatusCode.ServiceUnavailable, """{"private":"unneeded provider response"}""");
        var provider = Provider(handler);
        await Assert.ThrowsAsync<HostedPaymentProviderException>(() => provider.CreateInvoiceAsync("987", 600, "test", Ct));
        await Assert.ThrowsAsync<HostedPaymentProviderException>(() => provider.GetInvoiceAsync("321", "test", Ct));
        var error = await Assert.ThrowsAsync<HostedPaymentProviderException>(() => provider.CreateInvoiceAsync("987", 600, "test", Ct));
        Assert.DoesNotContain("private", error.ToString());
    }

    [Theory]
    [InlineData("https://elsewhere.example.invalid/main/apiredirectcreditcardwindow/test")]
    [InlineData("http://foreninglet.dk/main/apiredirectcreditcardwindow/test")]
    [InlineData("https://foreninglet.dk/main/anythingotherthancheckout/")]
    public async Task ProviderRejectsUndocumentedCheckoutUrls(string url)
    {
        var handler = new ScriptedHandler();
        handler.Respond(HttpMethod.Post, "/api/invoice?version=1", HttpStatusCode.Created,
            JsonSerializer.Serialize(new { invoice = new { id = 321, text = "Fastaval tilmelding test", total_amount = 600, credit_card_payment_url = url } }));
        await Assert.ThrowsAsync<HostedPaymentProviderException>(() => Provider(handler).CreateInvoiceAsync("987", 600, "test", Ct));
    }

    [Theory]
    [InlineData("[]", PaymentEvidence.AwaitingPayment)]
    [InlineData("[null]", PaymentEvidence.ManualReviewRequired)]
    [InlineData("""[{"MemberId":987,"Date":"2026-12-26","Debit":0,"Credit":600,"Type":"Payment"}]""", PaymentEvidence.ManualReviewRequired)]
    [InlineData("""[{"MemberId":987,"InvoiceId":"other","Date":"2026-12-26","Debit":0,"Credit":600,"Type":"Payment"}]""", PaymentEvidence.AwaitingPayment)]
    [InlineData("""[{"MemberId":988,"InvoiceId":"321","Date":"2026-12-26","Debit":0,"Credit":600,"Type":"Payment"}]""", PaymentEvidence.ManualReviewRequired)]
    [InlineData("""[{"MemberId":987,"InvoiceId":"321","Date":"2026-12-26","Debit":0,"Credit":599,"Type":"Payment"}]""", PaymentEvidence.ManualReviewRequired)]
    [InlineData("""[{"MemberId":987,"InvoiceId":"321","Date":"2026-12-26","Debit":0,"Credit":600,"Type":"Payment"},{"MemberId":987,"InvoiceId":"321","Date":"2026-12-26","Debit":100,"Credit":0,"Type":"Refund"}]""", PaymentEvidence.ManualReviewRequired)]
    [InlineData("""[{"MemberId":987,"InvoiceId":"321","Date":"2026-12-26","Debit":0,"Credit":600,"Type":"Payment"},{"MemberId":987,"InvoiceId":"321","Date":"2026-12-26","Debit":0,"Credit":600,"Type":"Payment"}]""", PaymentEvidence.ManualReviewRequired)]
    [InlineData("""[{"MemberId":987,"InvoiceId":"321","Date":"2026-12-26","Debit":0,"Credit":600,"Type":"Payment"}]""", PaymentEvidence.ExactPaymentObserved)]
    public async Task PaymentHistoryRequiresExactUnambiguousEvidence(string json, PaymentEvidence expected)
    {
        var handler = new ScriptedHandler();
        handler.Respond(HttpMethod.Get, "/api/payments/startdate/2026-12-26/enddate/2026-12-26?version=1", HttpStatusCode.OK, json);
        Assert.Equal(expected, await Provider(handler).ReadEvidenceAsync("987", "321", 600, Now.UtcDateTime, Ct));
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task OldAttemptCannotBeInterpretedAsUnpaidFromAnIncompleteDateWindow()
    {
        var handler = new ScriptedHandler();
        Assert.Equal(PaymentEvidence.ManualReviewRequired,
            await Provider(handler).ReadEvidenceAsync("987", "321", 600, Now.UtcDateTime.AddDays(-31), Ct));
        Assert.Equal(0, handler.Calls);
    }

    [PostgresFact]
    public async Task SecondRequestCannotCreateAnotherProviderInvoiceWhileFirstIsInFlight()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        var connectionString = database.Options.Extensions.OfType<RelationalOptionsExtension>().Single().ConnectionString;
        var handler = new ScriptedHandler();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        handler.Steps.Enqueue(async (request, ct) =>
        {
            Assert.Equal("/api/member?version=1", request.RequestUri!.PathAndQuery);
            entered.TrySetResult();
            await release.Task.WaitAsync(ct);
            return Json(HttpStatusCode.Created, """{"member":{"id":987}}""");
        });
        handler.Steps.Enqueue(async (request, ct) =>
        {
            Assert.Equal("/api/invoice?version=1", request.RequestUri!.PathAndQuery);
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var text = json.RootElement.GetProperty("invoice").GetProperty("description").GetString();
            return Json(HttpStatusCode.Created,
                JsonSerializer.Serialize(new { invoice = new { id = 321, text, total_amount = 600, credit_card_payment_url = CheckoutUrl } }));
        });
        await using var factory = new TestWebApplicationFactory();
        await using var host = Host(factory, handler, connectionString: connectionString);
        using var client = await Client(host);
        await Seed(host);

        var firstTask = client.PostAsJsonAsync(Create, new CreatePaymentRequestDto(PilotParticipantId), Ct);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            using var second = await client.PostAsJsonAsync(Create, new CreatePaymentRequestDto(PilotParticipantId), Ct);
            Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
            Assert.Equal(1, handler.Calls);
        }
        finally
        {
            release.TrySetResult();
        }
        using var first = await firstTask;
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(2, handler.Calls);
        Assert.Empty(handler.Steps);
        await using var db = new FastasysDbContext(database.Options);
        Assert.Single(await db.Payments.ToListAsync(Ct));
        Assert.Equal(50, (await db.Participants.SingleAsync(Ct)).AmountPaid);
    }

    [PostgresFact]
    public async Task ExplicitContactOptInUsesOnlyConfirmedContactFieldsAndProtectsCheckout()
    {
        var handler = new ScriptedHandler();
        handler.Steps.Enqueue(async (request, ct) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("/api/member?version=1", request.RequestUri!.PathAndQuery);
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var member = json.RootElement.GetProperty("member");
            Assert.Equal(5, member.EnumerateObject().Count());
            Assert.Equal("Testname", member.GetProperty("first_name").GetString());
            Assert.Equal("Notexported", member.GetProperty("last_name").GetString());
            Assert.Equal("notexported@example.invalid", member.GetProperty("email").GetString());
            Assert.Equal("+4512345678", member.GetProperty("mobile").GetString());
            Assert.Equal(345, member.GetProperty("activity_ids")[0].GetInt32());
            return Json(HttpStatusCode.Created, """{"member":{"id":987}}""");
        });
        handler.Steps.Enqueue(async (request, ct) =>
        {
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var description = json.RootElement.GetProperty("invoice").GetProperty("description").GetString();
            Assert.StartsWith("Fastaval tilmelding FS-", description);
            return Json(HttpStatusCode.Created, JsonSerializer.Serialize(new
            {
                invoice = new { id = 321, text = description, total_amount = 600, credit_card_payment_url = CheckoutUrl }
            }));
        });
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var factory = new TestWebApplicationFactory();
        await using var host = Host(factory, handler, connectionString: database.ConnectionString, useContact: true);
        using var client = await Client(host);
        await Seed(host);
        var response = await client.PostAsJsonAsync(Create, new CreatePaymentRequestDto(PilotParticipantId), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using var owner = new PaymentsDbContext(database.PaymentsOptions);
        var payment = await owner.Payments.AsNoTracking().SingleAsync(Ct);
        Assert.Equal("321", payment.ProviderInvoiceId);
        Assert.NotNull(payment.ProtectedCheckoutUrl);
        Assert.DoesNotContain(CheckoutUrl, payment.ProtectedCheckoutUrl);
        var keys = host.Services.GetRequiredService<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>();
        var protector = keys.CreateProtector("Fastasys.HostedCheckout.v1", payment.PaymentProvider,
            payment.ProviderAccountReference!, payment.TransactionId);
        Assert.Equal(CheckoutUrl, protector.Unprotect(payment.ProtectedCheckoutUrl));
    }

    [PostgresFact]
    public async Task MissingCheckoutAfterVerifiedInvoiceCreationRecoversThatInvoiceWithoutCreatingAnother()
    {
        var handler = new ScriptedHandler();
        handler.Respond(HttpMethod.Post, "/api/member?version=1", HttpStatusCode.Created, """{"member":{"id":987}}""");
        string? reference = null;
        handler.Steps.Enqueue(async (request, ct) =>
        {
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            reference = json.RootElement.GetProperty("invoice").GetProperty("description").GetString();
            return Json(HttpStatusCode.Created, JsonSerializer.Serialize(new { invoice = new { id = 321, text = reference, total_amount = 600 } }));
        });
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var factory = new TestWebApplicationFactory();
        await using var host = Host(factory, handler, connectionString: database.ConnectionString);
        using var client = await Client(host);
        await Seed(host);
        var first = await client.PostAsJsonAsync(Create, new CreatePaymentRequestDto(PilotParticipantId), Ct);
        Assert.Equal(HttpStatusCode.Conflict, first.StatusCode);
        await using (var owner = new PaymentsDbContext(database.PaymentsOptions))
        {
            var pending = await owner.Payments.AsNoTracking().SingleAsync(Ct);
            Assert.Equal("321", pending.ProviderInvoiceId);
            Assert.Null(pending.ProtectedCheckoutUrl);
        }
        handler.Respond(HttpMethod.Get, "/api/payments/startdate/2026-12-26/enddate/2026-12-26?version=1", HttpStatusCode.OK, "[]");
        handler.Respond(HttpMethod.Get, "/api/invoice/id/321?version=1", HttpStatusCode.OK,
            JsonSerializer.Serialize(new { id = 321, text = reference, total_amount = 600, credit_card_payment_url = CheckoutUrl }));
        var repeat = await client.PostAsJsonAsync(Create, new CreatePaymentRequestDto(PilotParticipantId), Ct);
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        Assert.Equal(CheckoutUrl, (await repeat.Content.ReadFromJsonAsync<HostedPaymentResponse>(Ct))!.CheckoutUrl);
        Assert.Equal(4, handler.Calls);
    }

    [PostgresFact]
    public async Task AStillPendingPreviousProviderBlocksCreationWithoutCallingEitherProvider()
    {
        var handler = new ScriptedHandler();
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var factory = new TestWebApplicationFactory();
        await using var host = Host(factory, handler, connectionString: database.ConnectionString);
        using var client = await Client(host);
        await Seed(host);
        await using (var owner = new PaymentsDbContext(database.PaymentsOptions))
        {
            owner.Payments.Add(new Fastasys.Modules.Payments.Persistence.Payment
            {
                ParticipantId = PilotParticipantId,
                PaymentProvider = "GoMember",
                ProviderAccountReference = "old-account",
                TransactionId = "old-transaction",
                Amount = 600,
                ProviderInvoiceId = "42",
            });
            await owner.SaveChangesAsync(Ct);
        }
        using var response = await client.PostAsJsonAsync(Create, new CreatePaymentRequestDto(PilotParticipantId), Ct);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("providerChanged", (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("reason").GetString());
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task ExistingMemberContactUpdateOmitsActivityIds()
    {
        var handler = new ScriptedHandler();
        handler.Steps.Enqueue(async (request, ct) =>
        {
            Assert.Equal(HttpMethod.Put, request.Method);
            Assert.Equal("/api/member/id/987?version=1", request.RequestUri!.PathAndQuery);
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var member = json.RootElement.GetProperty("member");
            Assert.Equal(4, member.EnumerateObject().Count());
            Assert.Equal("Updated", member.GetProperty("first_name").GetString());
            Assert.Equal("Name", member.GetProperty("last_name").GetString());
            Assert.Equal("example@example.invalid", member.GetProperty("email").GetString());
            Assert.Equal("+4512345678", member.GetProperty("mobile").GetString());
            Assert.False(member.TryGetProperty("activity_ids", out _));
            return Json(HttpStatusCode.OK, """{"member":{"id":987,"activity_ids":[345,456]}}""");
        });
        await Provider(handler).UpdateMemberContactAsync("987", new PaymentContact("Updated", "Name", "example@example.invalid", "+4512345678"), Ct);
        Assert.Equal(1, handler.Calls);
    }

    [PostgresFact]
    public async Task AWorkerResumesACommittedMemberKnownStageButNotAnAmbiguousInvoicePost()
    {
        var handler = new ScriptedHandler();
        handler.Steps.Enqueue(async (request, ct) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("/api/invoice?version=1", request.RequestUri!.PathAndQuery);
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var invoice = json.RootElement.GetProperty("invoice");
            Assert.Equal(987, invoice.GetProperty("member_id").GetInt64());
            Assert.Equal("Fastaval tilmelding FS-recover", invoice.GetProperty("description").GetString());
            return Json(HttpStatusCode.Created, """{"invoice":{"id":321,"text":"Fastaval tilmelding FS-recover","total_amount":600,"credit_card_payment_url":"https://foreninglet.dk/main/apiredirectcreditcardwindow/test-only"}}""");
        });
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var factory = new TestWebApplicationFactory();
        await using var host = Host(factory, handler, connectionString: database.ConnectionString);
        using var client = await Client(host);
        await Seed(host);
        await using (var owner = new PaymentsDbContext(database.PaymentsOptions))
        {
            owner.Payments.Add(new Fastasys.Modules.Payments.Persistence.Payment
            {
                ParticipantId = PilotParticipantId,
                PaymentProvider = "ForeningLet",
                ProviderAccountReference = "fixture-association",
                TransactionId = "FS-recover",
                Amount = 600,
                ProviderMemberId = "987",
                CheckoutStage = Fastasys.Modules.Payments.Persistence.CheckoutPreparationStage.MemberKnown,
            });
            await owner.SaveChangesAsync(Ct);
        }
        using var response = await client.PostAsJsonAsync(Create, new CreatePaymentRequestDto(PilotParticipantId), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, handler.Calls);

        // Model a worker crash after a provider invoice might have been created, before the ID was committed.
        // On restart the exact attempt persists, and no new provider POST is made.
        await using (var owner = new PaymentsDbContext(database.PaymentsOptions))
        {
            var payment = await owner.Payments.SingleAsync(Ct);
            payment.ProviderInvoiceId = null;
            payment.ProtectedCheckoutUrl = null;
            payment.CheckoutStage = Fastasys.Modules.Payments.Persistence.CheckoutPreparationStage.InvoiceCreating;
            await owner.SaveChangesAsync(Ct);
        }
        using var noRetry = await client.PostAsJsonAsync(Create, new CreatePaymentRequestDto(PilotParticipantId), Ct);
        Assert.Equal(HttpStatusCode.Conflict, noRetry.StatusCode);
        Assert.Equal(1, handler.Calls);
    }

    [PostgresTheory]
    [InlineData(false, 600)]
    [InlineData(true, 325)]
    public async Task ApprovedProductionHostedFlowQueuesAndReturnsOnlyVerifiedCheckoutAfterBackgroundProcessing(bool junior, int balance)
    {
        var handler = new ScriptedHandler();
        handler.Steps.Enqueue(async (request, ct) =>
        {
            Assert.Equal("/api/member?version=1", request.RequestUri!.PathAndQuery);
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var member = json.RootElement.GetProperty("member");
            Assert.Equal("Testname", member.GetProperty("first_name").GetString());
            Assert.Equal("Notexported", member.GetProperty("last_name").GetString());
            return Json(HttpStatusCode.Created, """{"member":{"id":987}}""");
        });
        handler.Steps.Enqueue(async (request, ct) =>
        {
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var description = json.RootElement.GetProperty("invoice").GetProperty("description").GetString();
            Assert.Equal((decimal)balance, json.RootElement.GetProperty("invoice").GetProperty("amount").GetDecimal());
            return Json(HttpStatusCode.Created, JsonSerializer.Serialize(new
            {
                invoice = new { id = 321, text = description, total_amount = balance, credit_card_payment_url = CheckoutUrl }
            }));
        });

        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var factory = new TestWebApplicationFactory();
        // Production environment is real app wiring with a strictly scripted provider, never a service account.
        await using var host = Host(factory, handler, connectionString: database.ConnectionString,
            environment: "Production", participantCheckout: true, productionApproved: true);
        using var client = host.CreateClient();
        await Seed(host, ticketPrice: junior ? 250 : 650);
        string token;
        int submissionId;
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var participant = await db.Participants.SingleAsync(Ct);
            participant.PasswordHash = "fixture-hash";
            if (junior)
            {
                participant.CategoryId = ParticipantCategory.JuniorId;
                participant.AmountPaid = 0;
                (await db.TicketTypes.SingleAsync(Ct)).Kind = TicketKind.Junior;
                db.ParticipantTickets.Add(new ParticipantTicket
                {
                    ParticipantId = participant.Id,
                    TicketType = new TicketType { Name = "Synthetic addon", Kind = TicketKind.Other, Price = 75 }
                });
            }
            var submission = new SignupSubmission
            {
                Token = new string('a', SignupSubmission.TokenLength),
                ParticipantId = participant.Id,
                Language = "da",
                CreatedAt = Now.UtcDateTime,
                ConfirmedAt = Now.UtcDateTime
            };
            db.SignupSubmissions.Add(submission);
            await db.SaveChangesAsync(Ct);
            submissionId = submission.Id;
            var links = scope.ServiceProvider.GetRequiredService<PublicPaymentLinks>();
            var link = links.Issue(new PaymentLinkSubject(participant.Id, submission.Id, submission.ParticipantId, participant.PasswordHash, true, false, false, true));
            Assert.NotNull(link);
            token = link["/payment#token=".Length..];

            // The queue is enlisted in the registration transaction: rollback cannot leave a checkout job.
            var queue = scope.ServiceProvider.GetRequiredService<IParticipantCheckoutQueue>();
            Assert.True(queue.Enabled);
            await using var transaction = await db.Database.BeginTransactionAsync(Ct);
            await queue.EnqueueAsync(participant.Id, submissionId, transaction.GetDbTransaction(), Ct);
            await transaction.RollbackAsync(Ct);
            Assert.Null(await queue.ReadAsync(participant.Id, submissionId, Ct));
        }
        var start = await client.PostAsJsonAsync("/api/public/payments/start", new { token }, Ct);
        Assert.Equal("pending", (await start.Content.ReadFromJsonAsync<PublicPaymentStart>(Ct))!.Status);
        Assert.Equal(0, handler.Calls);

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var processor = scope.ServiceProvider.GetRequiredService<ParticipantCheckoutProcessor>();
            Assert.True(await processor.ProcessOneAsync(Ct));
        }
        Assert.Equal(2, handler.Calls);
        var status = await client.PostAsJsonAsync("/api/public/payments/status", new { token }, Ct);
        var ready = await status.Content.ReadFromJsonAsync<PublicPaymentStart>(Ct);
        Assert.Equal("ready", ready!.Status);
        Assert.Equal(CheckoutUrl, ready.CheckoutUrl);
        Assert.Equal((decimal)balance, ready.Amount);
        // Reopening never creates another invoice; the same prepared checkout is returned.
        var reopened = await client.PostAsJsonAsync("/api/public/payments/start", new { token }, Ct);
        Assert.Equal(CheckoutUrl, (await reopened.Content.ReadFromJsonAsync<PublicPaymentStart>(Ct))!.CheckoutUrl);
        Assert.Equal(2, handler.Calls);
        if (junior)
        {
            // Even a previously valid capability and queued job become unavailable while on reserve.
            await using var changedScope = host.Services.CreateAsyncScope();
            var changedDb = changedScope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            (await changedDb.TicketTypes.SingleAsync(t => t.Kind == TicketKind.Junior, Ct)).Kind = TicketKind.JuniorReserve;
            await changedDb.SaveChangesAsync(Ct);
            var blocked = await client.PostAsJsonAsync("/api/public/payments/start", new { token }, Ct);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, blocked.StatusCode);
            var blockedStatus = await client.PostAsJsonAsync("/api/public/payments/status", new { token }, Ct);
            Assert.Equal("unavailable", (await blockedStatus.Content.ReadFromJsonAsync<PublicPaymentStart>(Ct))!.Status);
            var queue = changedScope.ServiceProvider.GetRequiredService<IParticipantCheckoutQueue>();
            await queue.RequeueAsync(PilotParticipantId, submissionId, Ct);
            Assert.True(await changedScope.ServiceProvider.GetRequiredService<ParticipantCheckoutProcessor>().ProcessOneAsync(Ct));
            Assert.Equal(ParticipantCheckoutState.Unavailable, (await queue.ReadAsync(PilotParticipantId, submissionId, Ct))!.State);
            Assert.Equal(2, handler.Calls);

            // A new accepted confirmation cannot replace the earlier potentially payable invoice.
            (await changedDb.TicketTypes.SingleAsync(t => t.Kind == TicketKind.JuniorReserve, Ct)).Kind = TicketKind.Junior;
            var reaccepted = new SignupSubmission
            {
                Token = new string('c', SignupSubmission.TokenLength),
                ParticipantId = PilotParticipantId,
                Language = "da",
                CreatedAt = Now.UtcDateTime.AddSeconds(1),
                ConfirmedAt = Now.UtcDateTime.AddSeconds(1)
            };
            changedDb.SignupSubmissions.Add(reaccepted);
            await changedDb.SaveChangesAsync(Ct);
            var links = changedScope.ServiceProvider.GetRequiredService<PublicPaymentLinks>();
            var participant = await changedDb.Participants.SingleAsync(Ct);
            var newToken = links.Issue(new PaymentLinkSubject(participant.Id, reaccepted.Id, participant.Id,
                participant.PasswordHash, true, false, false, true))!["/payment#token=".Length..];
            Assert.Equal("unavailable", (await (await client.PostAsJsonAsync("/api/public/payments/status", new { token }, Ct))
                .Content.ReadFromJsonAsync<PublicPaymentStart>(Ct))!.Status);
            Assert.Equal("pending", (await (await client.PostAsJsonAsync("/api/public/payments/start", new { token = newToken }, Ct))
                .Content.ReadFromJsonAsync<PublicPaymentStart>(Ct))!.Status);
            await using var reacceptedScope = host.Services.CreateAsyncScope();
            Assert.True(await reacceptedScope.ServiceProvider.GetRequiredService<ParticipantCheckoutProcessor>().ProcessOneAsync(Ct));
            Assert.Equal("reviewRequired", (await (await client.PostAsJsonAsync("/api/public/payments/status", new { token = newToken }, Ct))
                .Content.ReadFromJsonAsync<PublicPaymentStart>(Ct))!.Status);
            Assert.Equal(2, handler.Calls);
        }
        var wrong = await client.PostAsJsonAsync("/api/public/payments/status", new { token = token + "wrong" }, Ct);
        Assert.Null((await wrong.Content.ReadFromJsonAsync<PublicPaymentStart>(Ct))!.CheckoutUrl);
        await using var verify = new FastasysDbContext(database.Options);
        Assert.Equal(junior ? 0 : 50, (await verify.Participants.AsNoTracking().SingleAsync(Ct)).AmountPaid);
        Assert.Single(await verify.Payments.AsNoTracking().ToListAsync(Ct));
    }


    private sealed class LifecycleClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2027, 2, 15, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class LifecycleMail : IImmediateMailTransport
    {
        public bool IsConfigured => true;
        public List<(string Recipient, string Subject, string Body)> Messages { get; } = [];
        public Task<bool> SendAsync(string recipient, string subject, string body, CancellationToken ct)
        {
            Assert.EndsWith("@example.invalid", recipient);
            Messages.Add((recipient, subject, body));
            return Task.FromResult(true);
        }
    }

    // This crosses the actual anonymous HTTP boundary, all owning PostgreSQL contexts,
    // real template rendering and a restarted application. Only external delivery is replaced.
    [PostgresTheory]
    [InlineData("Deltager", false, 475, "da")]
    [InlineData("Juniordeltager", false, 250, "en")]
    [InlineData("Juniordeltager", true, 0, "en")]
    public async Task PublicRegistrationSurvivesRestartThroughVerifiedCheckoutAndReceipt(string category, bool reserve, int amount, string lang)
    {
        var clock = new LifecycleClock();
        var mail = new LifecycleMail();
        var handler = new ScriptedHandler();
        var providerEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowProvider = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var keyDirectory = Directory.CreateTempSubdirectory("fastasys-isolated-lifecycle-");
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        try
        {
            var draft = SignupParticipantProfilesPostgresTests.Draft(category,
                category == "Juniordeltager" ? "2014-11-09" : "1986-04-24", false,
                category == "Juniordeltager" ? "none" : "all", false, false, false, false);
            draft["practical"]!["efternavn"] = "Lifecycle";
            draft["practical"]!["mobiltlf"] = "+4512345678";
            await using (var seed = new FastasysDbContext(database.Options))
            {
                await SignupParticipantProfilesPostgresTests.Setup(seed, reserve ? 60 : 0);
                var practical = await seed.SignupFormPages.SingleAsync(page => page.Key == "practical", Ct);
                var definition = SignupFormJson.ParsePage(practical.Definition);
                var sections = definition.Sections!.ToArray();
                sections[0] = sections[0] with
                {
                    Items = [.. sections[0].Items!, new SignupItemDefinition { FieldKey = "efternavn", Type = "text_input", Required = true },
                        new SignupItemDefinition { FieldKey = "mobiltlf", Type = "telephone", Required = true }]
                };
                practical.Definition = SignupFormJson.Serialize(definition with { Sections = sections });
                await seed.SaveChangesAsync(Ct);
            }

            // Use the real production DI graph and the actual Kestrel HTTP listener. The only configured
            // payment and mail connections are this in-process scripted provider and capture transport.
            WebApplicationFactory<Program> CreateHost()
            {
                var host = new PostgresWebApplicationFactory(database.ConnectionString).WithWebHostBuilder(builder =>
                {
                    builder.UseEnvironment("Production");
                    builder.UseSetting("DataProtection:KeyDirectory", keyDirectory.FullName);
                    builder.ConfigureServices(services =>
                    {
                        services.RemoveAll<TimeProvider>();
                        services.AddSingleton<TimeProvider>(clock);
                        services.RemoveAll<IHostedPaymentProvider>();
                        services.AddSingleton<IHostedPaymentProvider>(new ForeningLetPaymentProvider(new HttpClient(handler),
                            Options.Create(new ForeningLetPaymentOptions
                            {
                                ApiUsername = "fixture-user",
                                ApiPassword = "fixture-password",
                                ActivityId = 345,
                                AccountReference = "fixture-association",
                            }), clock));
                        services.RemoveAll<IImmediateMailTransport>();
                        services.AddSingleton<IImmediateMailTransport>(mail);
                        // Explicitly pump the actual durable workers from separate scopes for deterministic assertions.
                        services.RemoveAll<IHostedService>();
                        services.PostConfigure<ParticipantCheckoutOptions>(options =>
                        {
                            options.Enabled = true;
                            options.ProductionApproved = true;
                            options.EnableVerifiedReconciliation = true;
                        });
                        services.PostConfigure<SignupConfirmationMailOptions>(options =>
                        {
                            options.DispatchEnabled = true;
                            options.ProductionApproved = true;
                            options.PublicBaseUrl = "https://fastasys.example.invalid";
                            options.RegistrationUrl = "https://fastasys.example.invalid/signup";
                            options.ContactEmail = "info@example.invalid";
                        });
                    });
                });
                host.UseKestrel(0);
                return host;
            }
            async Task<T> Read<T>(HttpResponseMessage response)
            {
                using (response)
                {
                    response.EnsureSuccessStatusCode();
                    return Assert.IsType<T>(await response.Content.ReadFromJsonAsync<T>(Ct));
                }
            }
            async Task<bool> Work<T>(WebApplicationFactory<Program> host, Func<T, Task<bool>> process) where T : notnull
            {
                await using var scope = host.Services.CreateAsyncScope();
                return await process(scope.ServiceProvider.GetRequiredService<T>());
            }
            static string LinkToken(string link) => Uri.UnescapeDataString(link[(link.IndexOf("#token=", StringComparison.Ordinal) + "#token=".Length)..]);

            SignupConfirmResponseDto confirmed;
            string reviewToken;
            await using (var host = CreateHost())
            {
                using var client = host.CreateClient();
                var request = new SignupSubmitRequestDto { Signup = draft, Language = lang };
                using (var closed = await client.PostAsJsonAsync("/api/signup/submit", request, Ct))
                    Assert.Equal(HttpStatusCode.Forbidden, closed.StatusCode);
                using var admin = await new TestHelper(host).CreateAdminClientAsync();
                using var release = await admin.PutAsJsonAsync("/api/management/signup-settings/public-release",
                    new { enabled = true, releaseRevision = 0, datesRevision = 1 }, Ct);
                release.EnsureSuccessStatusCode();
                var status = await Read<SignupStatusDto>(await client.GetAsync("/api/signup/status", Ct));
                Assert.True(status.PublicSignupReleased && status.IsSignupOpen);
                var quote = await Read<SignupQuoteDto>(await client.PostAsJsonAsync("/api/signup/quote", new SignupQuoteRequestDto(draft, lang, null), Ct));
                Assert.Equal(amount, quote.Total);
                var review = await Read<SignupSubmitResponseDto>(await client.PostAsJsonAsync("/api/signup/submit", request, Ct));
                Assert.Equal(amount, review.Result.Total);
                Assert.Empty(review.Result.Errors);
                reviewToken = Assert.IsType<string>(review.Token);
                confirmed = await Read<SignupConfirmResponseDto>(await client.PostAsJsonAsync("/api/signup/confirm", new SignupConfirmRequestDto { Token = reviewToken }, Ct));
                Assert.Equal(amount, confirmed.Result.Total);
                Assert.Equal(reserve ? "reserve" : category == "Juniordeltager" ? "accepted" : null, confirmed.Result.JuniorAdmission);
                Assert.True(confirmed.ConfirmationQueued);
                Assert.Equal(reserve, confirmed.PaymentLink is null);
                Assert.NotNull(confirmed.Info?.Password);
                Assert.NotNull(confirmed.RegistrationLink);
                using var repeated = await client.PostAsJsonAsync("/api/signup/confirm", new SignupConfirmRequestDto { Token = reviewToken }, Ct);
                Assert.Equal(HttpStatusCode.Conflict, repeated.StatusCode);
                Assert.Equal(0, handler.Calls);
                Assert.Empty(mail.Messages);
                await using var signup = new SignupDbContext(database.SignupOptions);
                var intent = await signup.MailIntents.AsNoTracking().SingleAsync(Ct);
                Assert.Equal(SignupConfirmationMailState.Queued, intent.State);
                Assert.DoesNotContain("synthetic@example.invalid", intent.ProtectedSnapshot!);
                await using var payments = new PaymentsDbContext(database.PaymentsOptions);
                Assert.Equal(reserve ? 0 : 1, await payments.CheckoutJobs.CountAsync(Ct));
                Assert.Empty(await payments.Payments.ToListAsync(Ct));
            }

            // Both the queued confirmation and the capability issued in the browser must survive an actual host restart.
            await using (var restarted = CreateHost())
            {
                using var client = restarted.CreateClient();
                var loaded = await Read<SignupLoadResponseDto>(await client.PostAsJsonAsync("/api/signup/load", new SignupLoadRequestDto
                { Id = confirmed.Info!.Id!.Value, Password = confirmed.Info.Password }, Ct));
                Assert.Equal("synthetic@example.invalid", (string?)loaded.Signup["email"]);
                Assert.Equal(confirmed.RegistrationLink, loaded.RegistrationLink);
                Assert.True(await Work<SignupConfirmationProcessor>(restarted, worker => worker.ProcessOneAsync(Ct)));
                Assert.False(await Work<SignupConfirmationProcessor>(restarted, worker => worker.ProcessOneAsync(Ct)));
                var confirmation = Assert.Single(mail.Messages);
                Assert.Equal("synthetic@example.invalid", confirmation.Recipient);
                Assert.DoesNotContain("guardian@example.invalid", confirmation.Body);
                Assert.DoesNotContain("foreninglet.dk", confirmation.Body);
                Assert.DoesNotContain(confirmed.Info.Password!, confirmation.Body);
                Assert.Contains("https://fastasys.example.invalid" + confirmed.RegistrationLink, confirmation.Body);
                var reviewCapability = await Read<PublicPaymentStart>(await client.PostAsJsonAsync("/api/public/payments/status", new { token = reviewToken }, Ct));
                Assert.Equal("unavailable", reviewCapability.Status);
                if (reserve)
                {
                    Assert.DoesNotContain("#token=", confirmation.Body);
                    Assert.Contains("waiting list", confirmation.Body, StringComparison.OrdinalIgnoreCase);
                    Assert.False(await Work<ParticipantCheckoutProcessor>(restarted, worker => worker.ProcessOneAsync(Ct)));
                    Assert.False(await Work<HostedPaymentReconciliationProcessor>(restarted, worker => worker.ProcessOneAsync(Ct)));
                    Assert.False(await Work<HostedPaymentReceiptProcessor>(restarted, worker => worker.ProcessOneAsync(Ct)));
                    Assert.Equal(0, handler.Calls);
                    return;
                }
                var token = LinkToken(confirmed.PaymentLink!);
                var match = System.Text.RegularExpressions.Regex.Match(confirmation.Body, @"https://fastasys\.example\.invalid/payment#token=[A-Za-z0-9_%\-]+");
                Assert.True(match.Success);
                var emailToken = LinkToken(match.Value);
                var waiting = await Read<PublicPaymentStart>(await client.PostAsJsonAsync("/api/public/payments/start", new { token }, Ct));
                Assert.Equal("pending", waiting.Status);
                Assert.Equal(amount, waiting.Amount);
                handler.Steps.Enqueue(async (request, ct) =>
                {
                    Assert.Equal("/api/member?version=1", request.RequestUri!.PathAndQuery);
                    using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                    var member = json.RootElement.GetProperty("member");
                    Assert.Equal("Synthetic", member.GetProperty("first_name").GetString());
                    Assert.Equal("Lifecycle", member.GetProperty("last_name").GetString());
                    Assert.Equal("synthetic@example.invalid", member.GetProperty("email").GetString());
                    Assert.Equal("12345678", member.GetProperty("mobile").GetString());
                    providerEntered.TrySetResult();
                    await allowProvider.Task.WaitAsync(ct);
                    return Json(HttpStatusCode.Created, """{"member":{"id":987}}""");
                });
                handler.Steps.Enqueue(async (request, ct) =>
                {
                    Assert.Equal("/api/invoice?version=1", request.RequestUri!.PathAndQuery);
                    using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                    var invoice = json.RootElement.GetProperty("invoice");
                    Assert.Equal(amount, invoice.GetProperty("amount").GetDecimal());
                    return Json(HttpStatusCode.Created, JsonSerializer.Serialize(new
                    {
                        invoice = new { id = 321, text = invoice.GetProperty("description").GetString(), total_amount = amount, credit_card_payment_url = CheckoutUrl }
                    }));
                });
                var checkoutWork = Work<ParticipantCheckoutProcessor>(restarted, worker => worker.ProcessOneAsync(Ct));
                try
                {
                    await providerEntered.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct);
                    // A provider that is deliberately still blocked cannot hold up the public payment page.
                    var pending = await Read<PublicPaymentStart>(await client.PostAsJsonAsync("/api/public/payments/status", new { token = emailToken }, Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct));
                    Assert.Equal("pending", pending.Status);
                    Assert.Equal(1, handler.Calls);
                }
                finally { allowProvider.TrySetResult(); }
                Assert.True(await checkoutWork);
                foreach (var capability in new[] { token, emailToken })
                {
                    var ready = await Read<PublicPaymentStart>(await client.PostAsJsonAsync("/api/public/payments/start", new { token = capability }, Ct));
                    Assert.Equal("ready", ready.Status);
                    Assert.Equal(CheckoutUrl, ready.CheckoutUrl);
                    Assert.Equal(amount, ready.Amount);
                }
                Assert.Equal(2, handler.Calls);
            }

            await using (var restartedAgain = CreateHost())
            {
                using var client = restartedAgain.CreateClient();
                var token = LinkToken(confirmed.PaymentLink!);
                var ready = await Read<PublicPaymentStart>(await client.PostAsJsonAsync("/api/public/payments/status", new { token }, Ct));
                Assert.Equal(CheckoutUrl, ready.CheckoutUrl);
                Assert.Equal(2, handler.Calls);
                clock.Now = clock.Now.AddMinutes(3);
                handler.Respond(HttpMethod.Get, "/api/payments/startdate/2027-02-15/enddate/2027-02-15?version=1", HttpStatusCode.OK,
                    JsonSerializer.Serialize(new[] { new { MemberId = 987, InvoiceId = "321", Date = "2027-02-15", Debit = 0, Credit = amount, Type = "Payment" } }));
                Assert.True(await Work<HostedPaymentReconciliationProcessor>(restartedAgain, worker => worker.ProcessOneAsync(Ct)));
                Assert.False(await Work<HostedPaymentReconciliationProcessor>(restartedAgain, worker => worker.ProcessOneAsync(Ct)));
                var settled = await Read<PublicPaymentStart>(await client.PostAsJsonAsync("/api/public/payments/status", new { token }, Ct));
                Assert.Equal("settled", settled.Status);
                Assert.Equal(amount, settled.Summary!.Paid);
                Assert.Single(mail.Messages); // Receipt is durable but not sent by browser status/return.
                await using var payments = new PaymentsDbContext(database.PaymentsOptions);
                var payment = await payments.Payments.AsNoTracking().SingleAsync(Ct);
                Assert.Equal(PaymentStatus.Completed, payment.Status);
                Assert.Equal(PaymentReceiptMailState.Queued, payment.ReceiptMailState);
                Assert.True(await Work<HostedPaymentReceiptProcessor>(restartedAgain, worker => worker.ProcessOneAsync(Ct)));
                Assert.False(await Work<HostedPaymentReceiptProcessor>(restartedAgain, worker => worker.ProcessOneAsync(Ct)));
                Assert.Equal(2, mail.Messages.Count);
                Assert.Equal("synthetic@example.invalid", mail.Messages[1].Recipient);
                Assert.Contains(amount.ToString(System.Globalization.CultureInfo.InvariantCulture), mail.Messages[1].Body);
                Assert.DoesNotContain("#token=", mail.Messages[1].Body);
                Assert.Equal(3, handler.Calls);
                Assert.Equal(PaymentReceiptMailState.Sent, (await payments.Payments.AsNoTracking().SingleAsync(Ct)).ReceiptMailState);
                await using var verify = new FastasysDbContext(database.Options);
                Assert.Equal(amount, (await verify.Participants.AsNoTracking().SingleAsync(p => p.Id == confirmed.Info!.Id, Ct)).AmountPaid);
                Assert.Equal(1, await verify.Payments.CountAsync(Ct));
            }
        }
        finally { keyDirectory.Delete(recursive: true); }
    }

    [PostgresTheory]
    [InlineData("exact", false, true, false, "send")]
    [InlineData("exact", false, true, true, "send")]
    [InlineData("exact", false, true, true, "manualOffer")]
    [InlineData("exact", false, true, false, "duplicateRecipient")]
    [InlineData("exact", true, true, false, "send")]
    [InlineData("partial", false, true, false, "send")]
    [InlineData("refund", false, true, false, "send")]
    [InlineData("awaiting", false, true, false, "send")]
    [InlineData("exact", false, false, false, "send")]
    [InlineData("exact", false, true, false, "held")]
    [InlineData("exact", false, true, false, "disabled")]
    [InlineData("exact", false, true, false, "changedRecipient")]
    [InlineData("exact", false, true, false, "captureMismatch")]
    [InlineData("exact", false, true, true, "reserveBefore")]
    [InlineData("exact", false, true, true, "reserveAfter")]
    [InlineData("exact", false, true, false, "staleSignup")]
    [InlineData("exact", false, true, false, "uncertain")]
    [InlineData("exact", false, true, false, "expired")]
    [InlineData("exact", false, true, false, "rollback")]
    [InlineData("exact", false, true, false, "template")]
    public async Task VerifiedProductionReconciliationPostsOnlyExactEvidenceOnce(string evidence, bool changedBalance, bool enabled, bool junior, string receiptMode)
    {
        var balance = junior ? 250 : 600;
        var exact = """[{"MemberId":987,"InvoiceId":"321","Date":"2026-12-26","Debit":0,"Credit":600,"Type":"Payment"}]""".Replace("600", balance.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var body = evidence switch
        {
            "partial" => exact.Replace("600", "599"),
            "refund" => """[{"MemberId":987,"InvoiceId":"321","Date":"2026-12-26","Debit":600,"Credit":0,"Type":"Refund"}]""",
            "awaiting" => "[]",
            _ => exact
        };
        var transport = new ReceiptTransport(receiptMode != "uncertain");
        var handler = new ScriptedHandler();
        if (enabled)
            handler.Respond(HttpMethod.Get, "/api/payments/startdate/2026-12-26/enddate/2026-12-26?version=1", HttpStatusCode.OK, body);
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var factory = new TestWebApplicationFactory();
        await using var host = Host(factory, handler, connectionString: database.ConnectionString, environment: "Production",
            participantCheckout: true, productionApproved: true, verifiedReconciliation: enabled, receiptMode: receiptMode, receiptTransport: transport);
        using var client = host.CreateClient();
        await Seed(host, ticketPrice: junior ? 250 : 650);
        int submissionId;
        string token;
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var participant = await db.Participants.SingleAsync(Ct);
            participant.PasswordHash = "fixture-hash";
            if (junior)
            {
                participant.CategoryId = ParticipantCategory.JuniorId;
                participant.AmountPaid = 0;
                (await db.TicketTypes.SingleAsync(Ct)).Kind = receiptMode == "reserveBefore" ? TicketKind.JuniorReserve : TicketKind.Junior;
            }
            if (changedBalance) participant.AmountPaid = 100;
            var submission = new SignupSubmission
            {
                Token = new string('b', SignupSubmission.TokenLength),
                ParticipantId = participant.Id,
                Language = junior ? "en" : "da",
                Data = receiptMode == "manualOffer"
                    ? JsonSerializer.Serialize(new { practical = new { email = participant.Email }, juniorOffer = new { previousSubmissionId = 42 } })
                    : receiptMode == "duplicateRecipient"
                    ? JsonSerializer.Serialize(new { practical = new { email = participant.Email }, repeated = new { email = participant.Email } })
                    : JsonSerializer.Serialize(new
                    {
                        practical = new { email = receiptMode == "captureMismatch" ? "old@example.invalid" : participant.Email },
                        junior = new Dictionary<string, string> { ["junior:contact_mail"] = "guardian@example.invalid" }
                    }),
                CreatedAt = Now.UtcDateTime,
                ConfirmedAt = Now.UtcDateTime,
            };
            db.SignupSubmissions.Add(submission);
            await db.SaveChangesAsync(Ct);
            submissionId = submission.Id;
            var links = scope.ServiceProvider.GetRequiredService<PublicPaymentLinks>();
            token = links.Issue(new PaymentLinkSubject(participant.Id, submission.Id, submission.ParticipantId,
                participant.PasswordHash, true, false, false, true))!["/payment#token=".Length..];
            var queue = scope.ServiceProvider.GetRequiredService<IParticipantCheckoutQueue>();
            await queue.EnqueueAsync(participant.Id, submissionId, null, Ct);
        }
        await using (var owner = new PaymentsDbContext(database.PaymentsOptions))
        {
            owner.Payments.Add(new Fastasys.Modules.Payments.Persistence.Payment
            {
                ParticipantId = PilotParticipantId,
                SignupSubmissionId = submissionId,
                ExpectedAmountPaid = junior ? 0 : 50,
                PaymentProvider = "ForeningLet",
                ProviderAccountReference = "fixture-association",
                ProviderMemberId = "987",
                ProviderInvoiceId = "321",
                TransactionId = "FS-reconcile",
                CheckoutStage = Fastasys.Modules.Payments.Persistence.CheckoutPreparationStage.InvoiceKnown,
                Amount = balance,
                CreatedAt = Now.UtcDateTime.AddMinutes(-1),
                ReconcileAfter = Now.UtcDateTime.AddSeconds(-1)
            });
            await owner.SaveChangesAsync(Ct);
        }
        async Task<bool> Process()
        {
            await using var scope = host.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<HostedPaymentReconciliationProcessor>().ProcessOneAsync(Ct);
        }
        if (receiptMode == "rollback")
        {
            // Fail the participant balance update after the owner has updated the payment/receipt in the same transaction.
            await using var reject = new FastasysDbContext(database.Options);
            await reject.Database.ExecuteSqlRawAsync("""ALTER TABLE participants ADD CONSTRAINT force_receipt_settlement_rollback CHECK ("AmountPaid" = 50)""", Ct);
            var failure = await Assert.ThrowsAsync<DbUpdateException>(Process);
            Assert.Equal(Npgsql.PostgresErrorCodes.CheckViolation, Assert.IsType<Npgsql.PostgresException>(failure.InnerException).SqlState);
            await using var verifyRollback = new PaymentsDbContext(database.PaymentsOptions);
            var rolledBack = await verifyRollback.Payments.AsNoTracking().SingleAsync(Ct);
            Assert.Equal(PaymentStatus.Pending, rolledBack.Status);
            Assert.Null(rolledBack.ReceiptMailState);
            Assert.Equal(50, (await reject.Participants.AsNoTracking().SingleAsync(Ct)).AmountPaid);
            Assert.Equal(0, transport.Calls);
            Assert.Equal(1, handler.Calls);
            return;
        }
        var attempts = await Task.WhenAll(Process(), Process());
        Assert.Equal(enabled ? 1 : 0, attempts.Count(x => x));
        Assert.False(await Process());
        Assert.Equal(enabled ? 1 : 0, handler.Calls);

        var settled = enabled && evidence == "exact" && !changedBalance && receiptMode != "reserveBefore";
        var review = enabled && (changedBalance || evidence is "partial" or "refund" || receiptMode == "reserveBefore");
        await using var verify = new FastasysDbContext(database.Options);
        Assert.Equal(settled ? (junior ? 250 : 650) : changedBalance ? 100 : junior ? 0 : 50, (await verify.Participants.AsNoTracking().SingleAsync(Ct)).AmountPaid);
        await using var paymentDb = new PaymentsDbContext(database.PaymentsOptions);
        var payment = await paymentDb.Payments.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(settled ? PaymentStatus.Completed : PaymentStatus.Pending, payment.Status);
        Assert.Equal(settled, payment.CompletedAt.HasValue);
        Assert.Equal(review, payment.ReconciliationReviewReason is not null);
        var job = await paymentDb.CheckoutJobs.AsNoTracking().SingleAsync(Ct);
        if (settled || review) Assert.Equal(settled ? ParticipantCheckoutState.Settled : ParticipantCheckoutState.ReviewRequired, job.State);
        var status = await client.PostAsJsonAsync("/api/public/payments/status", new { token }, Ct);
        if (settled) Assert.Equal("settled", (await status.Content.ReadFromJsonAsync<PublicPaymentStart>(Ct))!.Status);
        if (review && receiptMode != "reserveBefore") Assert.Equal("reviewRequired", (await status.Content.ReadFromJsonAsync<PublicPaymentStart>(Ct))!.Status);
        if (receiptMode == "reserveBefore") Assert.Equal("unavailable", (await status.Content.ReadFromJsonAsync<PublicPaymentStart>(Ct))!.Status);

        // Receipt mail is queued in the same monetary commit, never by browser status/return.
        Assert.Equal(0, transport.Calls);
        var expectedState = !settled || receiptMode == "disabled" ? (PaymentReceiptMailState?)null
            : receiptMode == "held" ? PaymentReceiptMailState.HeldForReview
            : receiptMode is "captureMismatch" or "duplicateRecipient" ? PaymentReceiptMailState.ReviewRequired : PaymentReceiptMailState.Queued;
        Assert.Equal(expectedState, payment.ReceiptMailState);
        Assert.Equal(expectedState == PaymentReceiptMailState.Queued, payment.ProtectedReceiptSnapshot is not null);
        if (payment.ProtectedReceiptSnapshot is { } protectedSnapshot)
        {
            Assert.DoesNotContain("notexported@example.invalid", protectedSnapshot);
            Assert.DoesNotContain("guardian@example.invalid", protectedSnapshot);
        }
        if (receiptMode is "changedRecipient" or "reserveAfter" or "staleSignup")
        {
            await using var changedScope = host.Services.CreateAsyncScope();
            var changedDb = changedScope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            if (receiptMode == "changedRecipient") (await changedDb.Participants.SingleAsync(Ct)).Email = "replacement@example.invalid";
            if (receiptMode == "reserveAfter") (await changedDb.TicketTypes.SingleAsync(Ct)).Kind = TicketKind.JuniorReserve;
            if (receiptMode == "staleSignup") changedDb.SignupSubmissions.Add(new SignupSubmission
            {
                Token = new string('s', SignupSubmission.TokenLength),
                ParticipantId = PilotParticipantId,
                Language = "da",
                CreatedAt = Now.UtcDateTime.AddSeconds(1),
                ConfirmedAt = Now.UtcDateTime.AddSeconds(1),
            });
            await changedDb.SaveChangesAsync(Ct);
        }
        if (receiptMode == "expired")
        {
            await paymentDb.Payments.ExecuteUpdateAsync(setters => setters.SetProperty(p => p.ReceiptMailState, PaymentReceiptMailState.Sending)
                .SetProperty(p => p.ReceiptMailUpdatedAt, Now.UtcDateTime.AddMinutes(-6)), Ct);
        }
        if (receiptMode == "template")
        {
            await using var overrideScope = host.Services.CreateAsyncScope();
            var communications = overrideScope.ServiceProvider.GetRequiredService<CommunicationsDbContext>();
            communications.EmailTemplateOverrides.Add(new Fastasys.Modules.Communications.Persistence.EmailTemplateOverride
            {
                Key = "payment-confirmation",
                Language = "da",
                Revision = 2,
                Subject = "Historical custom receipt",
                Body = "Hello {{firstName}}", // Required settled amount is missing.
            });
            await communications.SaveChangesAsync(Ct);
        }
        if (receiptMode is "held" or "disabled")
            host.Services.GetRequiredService<IOptions<SignupConfirmationMailOptions>>().Value.DispatchEnabled = true;
        async Task<bool> DispatchReceipt()
        {
            await using var scope = host.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<HostedPaymentReceiptProcessor>().ProcessOneAsync(Ct);
        }
        var mailed = await Task.WhenAll(DispatchReceipt(), DispatchReceipt());
        Assert.Equal(expectedState == PaymentReceiptMailState.Queued && receiptMode != "expired" ? 1 : 0, mailed.Count(x => x));
        Assert.False(await DispatchReceipt());
        var after = await paymentDb.Payments.AsNoTracking().SingleAsync(Ct);
        var sent = settled && (receiptMode is "send" or "manualOffer");
        Assert.Equal(sent || receiptMode == "uncertain" ? 1 : 0, transport.Calls);
        Assert.Equal(sent ? PaymentReceiptMailState.Sent : receiptMode is "changedRecipient" or "reserveAfter" or "staleSignup"
            ? PaymentReceiptMailState.Superseded : receiptMode is "uncertain" or "expired" or "template"
            ? PaymentReceiptMailState.ReviewRequired : expectedState, after.ReceiptMailState);
        Assert.Null(after.ProtectedReceiptSnapshot);
        await using (var reviewScope = host.Services.CreateAsyncScope())
        {
            var reviewRow = Assert.Single(await reviewScope.ServiceProvider.GetRequiredService<IHostedPaymentReview>().ListAsync(PilotParticipantId, Ct));
            Assert.Equal(after.ReceiptMailState?.ToString(), reviewRow.ReceiptMailState);
            Assert.Equal(after.ReceiptMailReason, reviewRow.ReceiptMailReason);
            Assert.Equal(after.ReceiptMailUpdatedAt, reviewRow.ReceiptMailUpdatedAt);
            Assert.DoesNotContain("ProtectedReceiptSnapshot", JsonSerializer.Serialize(reviewRow));
        }
        if (receiptMode is "uncertain" or "expired") Assert.Equal("deliveryUncertain", after.ReceiptMailReason);
        if (receiptMode == "template") Assert.Equal("templateNeedsReview", after.ReceiptMailReason);
        if (sent)
        {
            Assert.Equal("notexported@example.invalid", transport.Recipient);
            Assert.Contains(junior ? "Payment confirmation" : "Bekræftelse af betaling", transport.Subject);
            Assert.Contains(junior ? "250 DKK" : "600 kr.", transport.Body);
            Assert.DoesNotContain("650", transport.Body); // Whole adult registration price is not the settled amount.
            Assert.DoesNotContain("guardian@example.invalid", transport.Body);
            Assert.DoesNotContain("#token=", transport.Body);
            Assert.DoesNotContain(CheckoutUrl, transport.Body);
            Assert.DoesNotContain("fixture-association", transport.Body);
        }
        Assert.Equal(enabled ? 1 : 0, handler.Calls);
    }

    [PostgresTheory]
    [InlineData(ParticipantCategory.JuniorId)]
    [InlineData(ParticipantCategory.ParticipantId)]
    public async Task StaffPilotRejectsReserveEvenWithAnOrdinaryCategoryAndPositiveBalance(int categoryId)
    {
        var handler = new ScriptedHandler();
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var factory = new TestWebApplicationFactory();
        await using var host = Host(factory, handler, connectionString: database.ConnectionString);
        using var admin = await Client(host);
        await Seed(host, ticketPrice: 75);
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        var participant = await db.Participants.SingleAsync(Ct);
        participant.CategoryId = categoryId;
        db.ParticipantTickets.Add(new ParticipantTicket
        {
            ParticipantId = participant.Id,
            TicketType = new TicketType { Name = "Synthetic reserve", Kind = TicketKind.JuniorReserve, Price = 0 }
        });
        await db.SaveChangesAsync(Ct);
        using var blocked = await admin.PostAsJsonAsync(Create, new CreatePaymentRequestDto(PilotParticipantId), Ct);
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Contains("participantNotEligible", await blocked.Content.ReadAsStringAsync(Ct));
        Assert.Empty(await db.Payments.AsNoTracking().ToListAsync(Ct));
        Assert.Equal(0, handler.Calls);
    }

    [PostgresFact]
    public async Task ReserveWithExtraChargeCannotStartHostedCheckoutEvenIfAJobWasQueued()
    {
        var handler = new ScriptedHandler();
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var factory = new TestWebApplicationFactory();
        await using var host = Host(factory, handler, connectionString: database.ConnectionString, environment: "Production",
            participantCheckout: true, productionApproved: true);
        await Seed(host, ticketPrice: 75);
        using var client = host.CreateClient();
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        var participant = await db.Participants.SingleAsync(Ct);
        participant.CategoryId = ParticipantCategory.JuniorId;
        participant.AmountPaid = 0;
        participant.PasswordHash = "fixture-hash";
        db.ParticipantTickets.Add(new ParticipantTicket
        {
            ParticipantId = participant.Id,
            TicketType = new TicketType { Name = "Synthetic reserve", Kind = TicketKind.JuniorReserve, Price = 0 }
        });
        var submission = new SignupSubmission
        {
            Token = new string('e', SignupSubmission.TokenLength),
            ParticipantId = participant.Id,
            Language = "da",
            CreatedAt = Now.UtcDateTime,
            ConfirmedAt = Now.UtcDateTime
        };
        db.SignupSubmissions.Add(submission);
        await db.SaveChangesAsync(Ct);
        var links = scope.ServiceProvider.GetRequiredService<PublicPaymentLinks>();
        var subject = new PaymentLinkSubject(participant.Id, submission.Id, participant.Id, participant.PasswordHash, true, false, false, false);
        Assert.Null(links.Issue(subject));
        // Model a stale capability from an earlier eligible state and a previously queued job.
        var token = links.Issue(subject with { CheckoutEligible = true })!["/payment#token=".Length..];
        var blocked = await client.PostAsJsonAsync("/api/public/payments/start", new { token }, Ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, blocked.StatusCode);
        var queue = scope.ServiceProvider.GetRequiredService<IParticipantCheckoutQueue>();
        await queue.EnqueueAsync(participant.Id, submission.Id, null, Ct);
        Assert.True(await scope.ServiceProvider.GetRequiredService<ParticipantCheckoutProcessor>().ProcessOneAsync(Ct));
        Assert.Equal(ParticipantCheckoutState.Unavailable, (await queue.ReadAsync(participant.Id, submission.Id, Ct))!.State);
        Assert.Empty(await db.Payments.AsNoTracking().ToListAsync(Ct));
        Assert.Equal(0, handler.Calls);
    }

    [PostgresFact]
    public async Task UnapprovedProductionDoesNotIssueHostedLinksOrStartWorker()
    {
        var handler = new ScriptedHandler();
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var factory = new TestWebApplicationFactory();
        await using var host = Host(factory, handler, connectionString: database.ConnectionString,
            environment: "Production", participantCheckout: true, productionApproved: false);
        using var client = host.CreateClient();
        await using var scope = host.Services.CreateAsyncScope();
        var links = scope.ServiceProvider.GetRequiredService<PublicPaymentLinks>();
        Assert.False(links.IsHostedEnabled);
        Assert.False(await scope.ServiceProvider.GetRequiredService<ParticipantCheckoutProcessor>().ProcessOneAsync(Ct));
        Assert.Equal(0, handler.Calls);
    }

    [PostgresFact]
    public async Task DatabaseGuardRejectsConcurrentPendingAttemptsAcrossProvidersAndAccounts()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        db.Participants.Add(new Participant { Id = PilotParticipantId, FirstName = "Synthetic" });
        db.Payments.Add(new Payment
        {
            ParticipantId = PilotParticipantId,
            PaymentProvider = "ForeningLet",
            TransactionId = "test-a",
            ProviderAccountReference = "account-one",
            Amount = 600
        });
        await db.SaveChangesAsync(Ct);
        await using var concurrent = new FastasysDbContext(database.Options);
        concurrent.Payments.Add(new Payment
        {
            ParticipantId = PilotParticipantId,
            PaymentProvider = "GoMember",
            ProviderAccountReference = "account-two",
            TransactionId = "test-b",
            Amount = 600
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => concurrent.SaveChangesAsync(Ct));
        Assert.Single(await db.Payments.AsNoTracking().ToListAsync(Ct));
    }
}
