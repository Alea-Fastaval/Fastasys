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

public sealed class ForeningLetPaymentTests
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

    private static WebApplicationFactory<Program> Host(
        TestWebApplicationFactory factory, ScriptedHandler handler, bool enabled = true, bool isolated = true, bool configured = true,
        string? connectionString = null, string environment = "Testing"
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
            services.PostConfigure<OnlinePaymentPilotOptions>(options =>
            {
                options.Enabled = enabled;
                options.IsolatedTestAccountConfirmed = isolated;
                options.TestParticipantId = PilotParticipantId;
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
    public async Task DatabaseGuardRejectsConcurrentPendingProviderAttempts()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        db.Participants.Add(new Participant { Id = PilotParticipantId, FirstName = "Synthetic" });
        db.Payments.Add(new Payment
        {
            ParticipantId = PilotParticipantId,
            PaymentProvider = "ForeningLet",
            TransactionId = "test-a",
            Amount = 600
        });
        await db.SaveChangesAsync(Ct);
        await using var concurrent = new FastasysDbContext(database.Options);
        concurrent.Payments.Add(new Payment
        {
            ParticipantId = PilotParticipantId,
            PaymentProvider = "ForeningLet",
            TransactionId = "test-b",
            Amount = 600
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => concurrent.SaveChangesAsync(Ct));
        Assert.Single(await db.Payments.AsNoTracking().ToListAsync(Ct));
    }
}
