using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Communications.Notifications;
using Fastasys.ApiService.Modules.Communications.Templates;
using Fastasys.ApiService.Services;
using Fastasys.Tests.testHelpers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Fastasys.Tests;

public sealed class UserWelcomeEmailTests : IAsyncDisposable
{
    private readonly TestWebApplicationFactory factory = new();
    public ValueTask DisposeAsync() => factory.DisposeAsync();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string LoginUrl = "https://fastasys.example.invalid/login";
    private const string NewPassword = "synthetic-permanent-password";
    private const string Address = "synthetic-recipient@example.invalid";

    [Fact]
    public async Task AdminCreationRendersEditedTemplateAndRequiresNewPasswordBeforeIssuingToken()
    {
        var transport = new MemoryTransport();
        await using var host = Host(transport);
        using var admin = await AdminClientAsync(host);
        using (var scope = host.Services.CreateScope())
        {
            var editor = scope.ServiceProvider.GetRequiredService<IEmailTemplateEditor>();
            var current = (await editor.GetAsync("user-welcome", "da", Ct)).Value!;
            var updated = await editor.UpdateAsync("user-welcome", "da",
                new("Synthetic edited template", "URL: {{loginUrl}}\nUsername: {{username}}\nCode: {{temporaryPassword}}", current.Revision), Ct);
            Assert.Equal(EmailTemplateStatus.Success, updated.Status);
        }

        var username = $"welcome-{Guid.NewGuid():N}";
        using var created = await admin.PostAsJsonAsync("/api/users", Request(username), Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var payload = await created.Content.ReadAsStringAsync(Ct);
        var dto = JsonSerializer.Deserialize<UserDto>(payload, JsonSerializerOptions.Web)!;
        Assert.Equal("sent", dto.WelcomeEmailStatus);
        Assert.Equal(Address, transport.Recipient);
        Assert.Equal("Synthetic edited template", transport.Subject);
        Assert.True(transport.Body?.Contains(LoginUrl, StringComparison.Ordinal));
        Assert.True(transport.Body?.Contains(username, StringComparison.Ordinal));
        var code = transport.Body!.Split('\n')[2]["Code: ".Length..];
        Assert.Equal(20, code.Length);
        Assert.True(code.All(char.IsAsciiLetterOrDigit));
        Assert.False(payload.Contains(code, StringComparison.Ordinal));

        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var account = await db.Users.SingleAsync(u => u.Id == dto.Id, Ct);
            Assert.True(BCrypt.Net.BCrypt.Verify(code, account.PasswordHash));
            Assert.True(account.PasswordHash != code);
            Assert.True(account.TemporaryPasswordExpiresAt > DateTime.UtcNow);
        }

        using var client = host.CreateClient();
        using var initial = await client.PostAsJsonAsync("/api/auth/login", new LoginDto(username, code), Ct);
        Assert.Equal(HttpStatusCode.Conflict, initial.StatusCode);
        var challenge = await initial.Content.ReadAsStringAsync(Ct);
        Assert.Contains("temporaryPasswordChangeRequired", challenge);
        Assert.DoesNotContain("token", challenge, StringComparison.OrdinalIgnoreCase);
        Assert.False(challenge.Contains(code, StringComparison.Ordinal));
        using var unauthenticated = await client.GetAsync("/api/auth/me", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);

        using var invalid = await client.PostAsJsonAsync("/api/auth/login", new LoginDto(username, code, code), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var completed = await client.PostAsJsonAsync("/api/auth/login", new LoginDto(username, code, NewPassword), Ct);
        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        var session = await completed.Content.ReadFromJsonAsync<AuthResponseDto>(Ct);
        Assert.NotEmpty(session!.Token);
        using var rejected = await client.PostAsJsonAsync("/api/auth/login", new LoginDto(username, code), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
        using var normal = await client.PostAsJsonAsync("/api/auth/login", new LoginDto(username, NewPassword), Ct);
        Assert.Equal(HttpStatusCode.OK, normal.StatusCode);
    }

    [Fact]
    public async Task MissingConfigurationRejectsBeforeCreatingUserAndManualCreationDoesNotSend()
    {
        var transport = new MemoryTransport { IsConfigured = false };
        await using var host = Host(transport);
        using var admin = await AdminClientAsync(host);
        var username = $"welcome-{Guid.NewGuid():N}";
        using var response = await admin.PostAsJsonAsync("/api/users", Request(username), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var failure = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("welcomeEmailUnavailable", failure.GetProperty("code").GetString());
        Assert.Equal("smtp", failure.GetProperty("reason").GetString());
        using (var scope = host.Services.CreateScope())
            Assert.False(await scope.ServiceProvider.GetRequiredService<FastasysDbContext>().Users.AnyAsync(u => u.Username == username, Ct));

        using var manual = await admin.PostAsJsonAsync("/api/users", Request(username) with
        {
            SendWelcomeEmail = false,
            Password = NewPassword,
        }, Ct);
        Assert.Equal(HttpStatusCode.Created, manual.StatusCode);
        Assert.Equal(0, transport.Attempts);
    }

    [Theory]
    [InlineData("")]
    [InlineData("http://fastasys.example.invalid/login")]
    [InlineData("https://fastasys.example.invalid/login?redirect=other")]
    public async Task InvalidLoginUrlRejectsWithoutSendingOrCreatingUser(string url)
    {
        var transport = new MemoryTransport();
        await using var host = Host(transport, url);
        using var admin = await AdminClientAsync(host);
        var username = $"welcome-{Guid.NewGuid():N}";
        using var response = await admin.PostAsJsonAsync("/api/users", Request(username), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var failure = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("welcomeEmailUnavailable", failure.GetProperty("code").GetString());
        Assert.Equal("loginUrl", failure.GetProperty("reason").GetString());
        using var scope = host.Services.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<FastasysDbContext>().Users.AnyAsync(u => u.Username == username, Ct));
        Assert.Equal(0, transport.Attempts);
    }

    [Fact]
    public async Task InactiveAccountNeverSendsWelcomeMail()
    {
        var transport = new MemoryTransport();
        await using var host = Host(transport);
        using var admin = await AdminClientAsync(host);
        var username = $"welcome-{Guid.NewGuid():N}";
        using var response = await admin.PostAsJsonAsync("/api/users", Request(username) with { IsActive = false }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalidWelcomeEmailUser", (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
        using var manual = await admin.PostAsJsonAsync("/api/users", Request(username) with
        {
            IsActive = false,
            SendWelcomeEmail = false,
            Password = NewPassword,
        }, Ct);
        Assert.Equal(HttpStatusCode.Created, manual.StatusCode);
        Assert.Equal(0, transport.Attempts);
    }

    [Theory]
    [InlineData("Enabled", "false")]
    [InlineData("Enabled", "not-a-boolean")]
    [InlineData("Host", "")]
    [InlineData("Host", "smtp://mail.example.invalid")]
    [InlineData("Port", "not-a-port")]
    [InlineData("Port", "0")]
    [InlineData("Port", "65536")]
    [InlineData("Username", "")]
    [InlineData("Password", "")]
    [InlineData("From", "invalid address")]
    public void InvalidSmtpSettingsFailClosedWithoutNetwork(string key, string value)
    {
        var settings = ValidSmtpSettings();
        settings["TemplateMail:" + key] = value;
        var transport = new SmtpMailTransport(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        Assert.False(transport.IsConfigured);
    }

    [Fact]
    public void ExplicitCompleteSmtpSettingsAreSupportedWithoutNetwork()
    {
        var transport = new SmtpMailTransport(new ConfigurationBuilder().AddInMemoryCollection(ValidSmtpSettings()).Build());
        Assert.True(transport.IsConfigured);
    }

    private static Dictionary<string, string?> ValidSmtpSettings() => new()
    {
        ["TemplateMail:Enabled"] = "true",
        ["TemplateMail:Host"] = "mail.example.invalid",
        ["TemplateMail:Username"] = "sender@example.invalid",
        ["TemplateMail:Password"] = "synthetic-only",
        ["TemplateMail:From"] = "sender@example.invalid",
        // No port configured: mandatory STARTTLS defaults to 587.
    };

    [Fact]
    public async Task DeliveryFailureReturnsCreatedButNotSentAndExpiredCodeCannotSignIn()
    {
        var transport = new MemoryTransport { Delivered = false };
        await using var host = Host(transport);
        using var admin = await AdminClientAsync(host);
        var username = $"welcome-{Guid.NewGuid():N}";
        using var created = await admin.PostAsJsonAsync("/api/users", Request(username), Ct);
        var dto = await created.Content.ReadFromJsonAsync<UserDto>(Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal("failed", dto!.WelcomeEmailStatus);
        var code = transport.Body!.Split('\n').Single(line => line.StartsWith("Midlertidig adgangskode: ", StringComparison.Ordinal))["Midlertidig adgangskode: ".Length..];
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var account = await db.Users.SingleAsync(u => u.Id == dto.Id, Ct);
            account.TemporaryPasswordExpiresAt = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync(Ct);
        }
        using var client = host.CreateClient();
        using var expired = await client.PostAsJsonAsync("/api/auth/login", new LoginDto(username, code, NewPassword), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
        using var reset = await admin.PutAsJsonAsync($"/api/users/{dto.Id}", new UpdateUserRequestDto(Address, "Example", "Account", true, NewPassword, []), Ct);
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        using var login = await client.PostAsJsonAsync("/api/auth/login", new LoginDto(username, NewPassword), Ct);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [PostgresFact]
    public async Task MigrationPreservesOrdinaryUsersAndRollbackRevokesTemporaryCredentials()
    {
        const string previous = "20261228153318_TransferOrganizerAreasOwnership";
        await using var database = await PostgresTestDatabase.CreateAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(previous, Ct);
        var existingId = await PostgresTestDatabase.InsertLegacyUserAsync(db,
            new User { Username = "ordinary", PasswordHash = TestHelper.TestPasswordHash }, Ct);
        await migrator.MigrateAsync(cancellationToken: Ct);
        var existing = await db.Users.AsNoTracking().SingleAsync(u => u.Id == existingId, Ct);
        Assert.True(existing.IsActive);
        Assert.Null(existing.TemporaryPasswordExpiresAt);
        Assert.True(existing.PasswordHash == TestHelper.TestPasswordHash);

        var temporary = new User
        {
            Username = "pending",
            PasswordHash = TestHelper.TestPasswordHash,
            TemporaryPasswordExpiresAt = DateTime.UtcNow.AddHours(48),
        };
        db.Users.Add(temporary);
        await db.SaveChangesAsync(Ct);

        // A second request that read the same temporary credential must not overwrite
        // the chosen password after a concurrent first login has completed.
        await using var first = new FastasysDbContext(database.Options);
        await using var second = new FastasysDbContext(database.Options);
        var accepted = await first.Users.SingleAsync(u => u.Id == temporary.Id, Ct);
        var stale = await second.Users.SingleAsync(u => u.Id == temporary.Id, Ct);
        accepted.TemporaryPasswordExpiresAt = null;
        accepted.PasswordHash = TestHelper.GetSeedPasswordHash(NewPassword);
        await first.SaveChangesAsync(Ct);
        stale.TemporaryPasswordExpiresAt = null;
        stale.PasswordHash = TestHelper.GetSeedPasswordHash("another-synthetic-password");
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync(Ct));

        db.Users.Add(new User
        {
            Username = "still-pending",
            PasswordHash = TestHelper.TestPasswordHash,
            TemporaryPasswordExpiresAt = DateTime.UtcNow.AddHours(48)
        });
        await db.SaveChangesAsync(Ct);
        await migrator.MigrateAsync(previous, Ct);
        Assert.True(await db.Database.SqlQuery<bool>(
            $"""SELECT "IsActive" AS "Value" FROM users WHERE "Username" = {"ordinary"}""").SingleAsync(Ct));
        Assert.False(await db.Database.SqlQuery<bool>(
            $"""SELECT "IsActive" AS "Value" FROM users WHERE "Username" = {"still-pending"}""").SingleAsync(Ct));
        Assert.True(await db.Database.SqlQuery<bool>(
            $"""SELECT ("PasswordHash" = '') AS "Value" FROM users WHERE "Username" = {"still-pending"}""").SingleAsync(Ct));
    }

    private WebApplicationFactory<Program> Host(MemoryTransport transport, string loginUrl = LoginUrl) => factory.WithWebHostBuilder(builder =>
    {
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?> { ["TemplateMail:LoginUrl"] = loginUrl }));
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IImmediateMailTransport>();
            services.AddSingleton<IImmediateMailTransport>(transport);
        });
    });

    private static CreateUserRequestDto Request(string username) => new(username, null, Address, "Example", "Account", true, [], SendWelcomeEmail: true);

    private static async Task<HttpClient> AdminClientAsync(WebApplicationFactory<Program> host)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        var user = new User
        {
            Username = $"test-admin-{Guid.NewGuid():N}",
            PasswordHash = TestHelper.TestPasswordHash,
            IsActive = true,
            UserRoles = [new UserRole { Role = new Role { Name = "Admin" } }],
        };
        db.Users.Add(user);
        await db.SaveChangesAsync(Ct);
        var token = await scope.ServiceProvider.GetRequiredService<IAuthService>().LoginAsync(new(user.Username, TestHelper.TestPassword));
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token!.Token);
        return client;
    }

    // Only synthetic test credentials are captured in process memory, not persisted or logged.
    private sealed class MemoryTransport : IImmediateMailTransport
    {
        public bool IsConfigured { get; init; } = true;
        public bool Delivered { get; init; } = true;
        public int Attempts { get; private set; }
        public string? Recipient { get; private set; }
        public string? Subject { get; private set; }
        public string? Body { get; private set; }

        public Task<bool> SendAsync(string recipient, string subject, string body, CancellationToken ct)
        {
            Attempts++;
            Recipient = recipient;
            Subject = subject;
            Body = body;
            return Task.FromResult(Delivered);
        }
    }
}
