using System.Net.Http.Json;
using System.Text.Json;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Signup.Forms;
using Fastasys.ApiService.Modules.Signup.Public;
using Fastasys.ApiService.Workflows.Signup;
using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.ApiService.Modules.Payments.Hosted;
using Fastasys.ApiService.Modules.Payments.Public;
using Fastasys.ApiService.Workflows.Payments;
using Fastasys.ApiService.Modules.Communications.Notifications;
using Fastasys.ApiService.Modules.Signup.Confirmation;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Fastasys.Tests;

public sealed partial class ForeningLetPaymentTests
{
    [PostgresFact]
    public async Task ReusableAccessLinkLoadsUntilCutoffAndRevocationInvalidatesItsSessions()
    {
        var clock = new RecoveryClock();
        var provider = new ScriptedHandler();
        var mail = new ReceiptTransport();
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var factory = new PostgresWebApplicationFactory(database.ConnectionString);
        await using var host = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:DefaultConnection", database.ConnectionString);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(clock);
                services.RemoveAll<IDataProtectionProvider>();
                services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
                services.RemoveAll<IHostedService>();
                services.RemoveAll<IHostedPaymentProvider>();
                services.AddSingleton<IHostedPaymentProvider>(Provider(provider, true));
                services.RemoveAll<IImmediateMailTransport>();
                services.AddSingleton<IImmediateMailTransport>(mail);
                services.PostConfigure<ParticipantCheckoutOptions>(options =>
                {
                    options.Enabled = true;
                    options.ProductionApproved = true;
                });
                services.PostConfigure<SignupConfirmationMailOptions>(options =>
                {
                    options.DispatchEnabled = true;
                    options.ProductionApproved = true;
                    options.PublicBaseUrl = "https://fastasys.example.invalid";
                    options.RegistrationUrl = "https://festival.example.invalid/signup";
                    options.ContactEmail = "info@example.invalid";
                });
            });
        });
        using var client = host.CreateClient();
        const int id = 223;
        const int other = 224;
        const string password = "123456";
        const string email = "shared@example.invalid";
        await using (var db = new FastasysDbContext(database.Options))
        {
            await SignupParticipantProfilesPostgresTests.Setup(db, 0);
            db.SignupConfigModules.Add(new SignupConfigModule
            {
                Key = SignupPublicRelease.Key,
                Revision = 1,
                Definition = new SignupPublicRelease(1, true, 1, 2027).Definition()
            });
            foreach (var number in new[] { id, other })
            {
                db.Participants.Add(new Fastasys.ApiService.Data.Entities.Participant
                {
                    Id = number,
                    FirstName = "Synthetic",
                    LastName = "Fixture",
                    Email = email,
                    PhoneNumber = "+4512345678",
                    BirthDate = new DateOnly(1986, 4, 24),
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword(password),
                    CategoryId = Fastasys.ApiService.Data.Entities.ParticipantCategory.ParticipantId
                });
                db.SignupSubmissions.Add(new SignupSubmission
                {
                    Token = number.ToString().PadLeft(SignupSubmission.TokenLength, '0'),
                    ParticipantId = number,
                    Language = "da",
                    Data = JsonSerializer.Serialize(new { practical = new { email } }),
                    CreatedAt = clock.Current.UtcDateTime.AddDays(-1),
                    ConfirmedAt = clock.Current.UtcDateTime.AddDays(-1)
                });
            }
            await db.SaveChangesAsync(Ct);
        }
        async Task<SignupLoadResponseDto> Manual(int number)
        {
            var response = await client.PostAsJsonAsync("/api/signup/load", new { id = number, password }, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<SignupLoadResponseDto>(Ct))!;
        }

        var first = await Manual(id);
        Assert.NotNull(first.RegistrationLink);
        Assert.StartsWith("/signup#access=", first.RegistrationLink);
        var token = first.RegistrationLink!["/signup#access=".Length..];
        Assert.Equal(64, token.Length);
        Assert.Equal(first.RegistrationLink, (await Manual(id)).RegistrationLink);
        Assert.NotEqual(first.RegistrationLink, (await Manual(other)).RegistrationLink);
        const string redeemPath = "/api/signup/access/redeem";
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.GetAsync(redeemPath, Ct)).StatusCode);
        async Task<string> Redeem(string bearer)
        {
            var response = await client.PostAsJsonAsync(redeemPath, new { token = bearer }, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct));
            Assert.False(body.TryGetProperty("password", out _));
            return body.GetProperty("accessSession").GetString()!;
        }

        var session = await Redeem(token);
        clock.Current = clock.Current.AddMinutes(31);
        Assert.False((await client.PostAsJsonAsync("/api/signup/load", new { accessSession = session }, Ct)).IsSuccessStatusCode);
        session = await Redeem(token);
        var second = await Redeem(token);
        var loaded = await client.PostAsJsonAsync("/api/signup/load", new { accessSession = session }, Ct);
        var loadedSignup = (await loaded.Content.ReadFromJsonAsync<SignupLoadResponseDto>(Ct))!;
        Assert.Equal(id, loadedSignup.Id);
        Assert.False((await client.PostAsJsonAsync("/api/signup/load", new { id = other, accessSession = session }, Ct)).IsSuccessStatusCode);
        Assert.False((await client.PostAsJsonAsync("/api/signup/submit", new
        {
            signup = new { },
            lang = "da",
            info = new { id = other, accessSession = session }
        }, Ct)).IsSuccessStatusCode);

        var draft = SignupParticipantProfilesPostgresTests.Draft("Deltager", "1986-04-24", false, "all", false, false, false, false);
        draft["practical"]!["email"] = email;
        var reviewResponse = await client.PostAsJsonAsync("/api/signup/submit", new
        {
            signup = draft,
            lang = "da",
            info = new { id, accessSession = session }
        }, Ct);
        Assert.Equal(HttpStatusCode.OK, reviewResponse.StatusCode);
        var review = (await reviewResponse.Content.ReadFromJsonAsync<SignupSubmitResponseDto>(Ct))!;
        var confirmedResponse = await client.PostAsJsonAsync("/api/signup/confirm", new
        {
            token = review.Token,
            info = new { id, accessSession = session }
        }, Ct);
        Assert.Equal(HttpStatusCode.OK, confirmedResponse.StatusCode);
        var confirmed = (await confirmedResponse.Content.ReadFromJsonAsync<SignupConfirmResponseDto>(Ct))!;
        Assert.Null(confirmed.Info?.Password);
        Assert.Null(confirmed.RegistrationLink);
        Assert.Equal(first.RegistrationLink, (await Manual(id)).RegistrationLink);

        draft["practical"]!["fornavn"] = "Should not be saved";
        var staleResponse = await client.PostAsJsonAsync("/api/signup/submit", new
        {
            signup = draft,
            lang = "da",
            info = new { id, accessSession = session }
        }, Ct);
        Assert.Equal(HttpStatusCode.OK, staleResponse.StatusCode);
        var stale = (await staleResponse.Content.ReadFromJsonAsync<SignupSubmitResponseDto>(Ct))!;
        var revokePath = $"/api/admin/participants/{id}/signup-access/revoke";
        using var nonAdmin = await Client(host, false);
        using var admin = await Client(host);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync(revokePath, null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await nonAdmin.PostAsync(revokePath, null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync(revokePath, null, Ct)).StatusCode);
        await using (var audit = new FastasysDbContext(database.Options))
        {
            var entry = Assert.Single(await audit.Set<Fastasys.ApiService.Data.Entities.AuditEntry>().AsNoTracking()
                .Where(a => a.TargetType == "Participant" && a.TargetId == id.ToString() && a.Action == "revoke").ToListAsync(Ct));
            Assert.Equal(new[] { "SignupAccessLink" }, entry.ChangedFields);
        }
        var rejected = await client.PostAsJsonAsync("/api/signup/confirm", new
        {
            token = stale.Token,
            info = new { id, accessSession = session }
        }, Ct);
        Assert.False(rejected.IsSuccessStatusCode);
        await using (var verify = new FastasysDbContext(database.Options))
        {
            Assert.Null((await verify.SignupSubmissions.AsNoTracking().SingleAsync(s => s.Token == stale.Token, Ct)).ConfirmedAt);
            Assert.Equal("Synthetic", (await verify.Participants.AsNoTracking().SingleAsync(p => p.Id == id, Ct)).FirstName);
        }
        Assert.False((await client.PostAsJsonAsync(redeemPath, new { token }, Ct)).IsSuccessStatusCode);
        Assert.False((await client.PostAsJsonAsync("/api/signup/load", new { accessSession = session }, Ct)).IsSuccessStatusCode);
        Assert.False((await client.PostAsJsonAsync("/api/signup/load", new { accessSession = second }, Ct)).IsSuccessStatusCode);
        Assert.False((await client.PostAsJsonAsync("/api/signup/quote", new
        {
            signup = new { },
            lang = "da",
            quoteAccess = loadedSignup.QuoteAccess
        }, Ct)).IsSuccessStatusCode);
        var replacement = await Manual(id);
        Assert.NotEqual(first.RegistrationLink, replacement.RegistrationLink);
        clock.Current = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);
        Assert.False((await client.PostAsJsonAsync(redeemPath, new { token = replacement.RegistrationLink!["/signup#access=".Length..] }, Ct)).IsSuccessStatusCode);
        Assert.Null((await Manual(id)).RegistrationLink);
        await using (var scope = host.Services.CreateAsyncScope())
            Assert.True(await scope.ServiceProvider.GetRequiredService<SignupConfirmationProcessor>().ProcessOneAsync(Ct));
        Assert.Equal(1, mail.Calls);
        Assert.DoesNotContain("#access=", mail.Body);
        Assert.Contains("https://festival.example.invalid/signup", mail.Body);
        Assert.Contains("https://fastasys.example.invalid/payment#token=", mail.Body);
        Assert.Equal(0, provider.Calls);
    }
}
