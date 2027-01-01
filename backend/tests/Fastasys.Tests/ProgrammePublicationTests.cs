using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Fastasys.ApiService;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Activities.Programme;
using Fastasys.Tests.testHelpers;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Fastasys.Tests;

public sealed class ProgrammePublicationTests(PostgresHttpFixture fixture) : IClassFixture<PostgresHttpFixture>
{
    private const string Path = "/api/programme/v1/activities";
    private const string Issuer = "https://keycloak.example.invalid/realms/test";
    private const string Audience = "fastasys-programme";
    private const string ClientId = "wordpress-test";
    private const string Subject = "test-service-account";

    [PostgresFact]
    public async Task KeycloakServiceIdentityRequiresCorrectSignatureIssuerAudienceAccountScopeAndLifetime()
    {
        var ct = TestContext.Current.CancellationToken;
        using var key = RSA.Create(2048);
        using var wrong = RSA.Create(2048);
        using var host = EnabledHost(key);
        using var client = host.CreateClient();
        using var disabled = fixture.Factory.CreateClient();
        using var staff = await new TestHelper(host).CreateClientWithPrivilegeAsync("activity_edit");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Path, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await staff.GetAsync(Path, ct)).StatusCode);
        disabled.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(key));
        Assert.Equal(HttpStatusCode.Unauthorized, (await disabled.GetAsync(Path, ct)).StatusCode);

        foreach (var token in new[]
        {
            Token(wrong), Token(key, issuer: Issuer + "/bad"), Token(key, audience: Audience + "/"),
            Token(key, client: "other-client"), Token(key, subject: "ordinary-user"),
            Token(key, lifetimeSeconds: 301), Token(key, tokenType: "ID"), Token(key, expired: true)
        })
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Path, ct)).StatusCode);
        }

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(key, scope: "programme:read:all"));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Path, ct)).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(key, scope: "openid programme:read"));
        var result = await client.GetAsync(Path, ct);
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        Assert.True(result.Headers.CacheControl?.NoStore);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/activities", ct)).StatusCode);
    }

    [PostgresFact]
    public async Task ExplicitPublicationIsYearScopedBilingualAndIndependentOfSignupWithArtworkAndOccurrences()
    {
        var ct = TestContext.Current.CancellationToken;
        using var key = RSA.Create(2048);
        using var host = EnabledHost(key);
        using var reader = host.CreateClient();
        reader.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(key));
        var helper = new TestHelper(host);
        using var editor = await helper.CreateClientWithPrivilegeAsync("activity_edit");
        using var publisherOnly = await helper.CreateClientWithPrivilegeAsync("programme_publish");
        using var publisher = await helper.CreateClientWithPrivilegeAsync(["programme_publish", "activity_edit"]);
        using var scoped = await helper.CreateClientWithPrivilegeAsync(["programme_publish", "activity_junior_manage"]);
        using var visitor = host.CreateClient();

        var activities = new List<Activity>();
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            foreach (var type in new[] { ActivityType.Scenario, ActivityType.Quest, ActivityType.BoardGame, ActivityType.Junior, ActivityType.System })
            {
                var a = new Activity
                {
                    Title = $"DA-{type}",
                    TitleEnglish = $"EN-{type}",
                    TeaserDanish = "kort",
                    TeaserEnglish = "short",
                    DescriptionDanish = "Lang dansk",
                    DescriptionEnglish = "Long English",
                    Author = "Public credit",
                    Note = "SECRET-NOTE",
                    Type = type,
                    CanSignUp = true,
                    WordPressId = 987654,
                    Price = 85,
                    MaxSignups = 91
                };
                db.Activities.Add(a);
                activities.Add(a);
            }
            await db.SaveChangesAsync(ct);
            var start = new DateTime(2027, 3, 25, 10, 0, 0, DateTimeKind.Utc);
            db.Schedules.AddRange(new Schedule
            {
                ActivityId = activities[0].Id,
                StartTime = start,
                EndTime = start.AddHours(1),
                BriefingStartTime = start.AddHours(-1),
                AdditionalBlocks = [new ScheduleBlock { StartTime = start.AddHours(2), EndTime = start.AddHours(3) }]
            }, new Schedule { ActivityId = activities[0].Id, StartTime = start.AddYears(-1), EndTime = start.AddYears(-1).AddHours(1) },
                new Schedule { ActivityId = activities[0].Id, StartTime = start.AddHours(4), EndTime = start.AddHours(5), CancelledAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(ct);
        }
        var scenario = activities[0].Id;
        var publishPath = $"/api/activities/{scenario}/programme-publication";
        async Task<ProgrammePublicationChange> PublishPayload(int id)
        {
            var state = await publisher.GetFromJsonAsync<Fastasys.Modules.Activities.Programme.ProgrammePublicationStatus>(
                $"/api/activities/{id}/programme-publication", ct);
            Assert.NotNull(state);
            return new ProgrammePublicationChange(state.FestivalYear, true, state.ActivityUpdatedAt);
        }
        var publish = await PublishPayload(scenario);
        Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync($"{Path}/{scenario}", ct)).StatusCode);
        Assert.Contains($"DA-{ActivityType.Scenario}", await visitor.GetStringAsync("/api/signup/activities", ct));
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.PutAsJsonAsync(publishPath, publish, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await publisherOnly.PutAsJsonAsync(publishPath, publish, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scoped.PutAsJsonAsync(publishPath, publish, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await reader.PutAsJsonAsync(publishPath, publish, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await publisher.PutAsJsonAsync(publishPath, publish with { FestivalYear = 2026 }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await publisher.PutAsJsonAsync($"/api/activities/{activities[4].Id}/programme-publication", publish, ct)).StatusCode);
        foreach (var activity in activities.Take(4))
            Assert.Equal(HttpStatusCode.NoContent, (await publisher.PutAsJsonAsync($"/api/activities/{activity.Id}/programme-publication", await PublishPayload(activity.Id), ct)).StatusCode);
        using var list = JsonDocument.Parse(await reader.GetStringAsync(Path + "?limit=2", ct));
        Assert.Equal(2027, list.RootElement.GetProperty("festivalYear").GetInt32());
        Assert.Equal(2, list.RootElement.GetProperty("activities").GetArrayLength());
        var next = list.RootElement.GetProperty("nextAfterId").GetInt32();
        using var remaining = JsonDocument.Parse(await reader.GetStringAsync(Path + $"?afterId={next}", ct));
        Assert.Equal(2, remaining.RootElement.GetProperty("activities").GetArrayLength());
        foreach (var activity in activities.Take(4))
        {
            using var typed = JsonDocument.Parse(await reader.GetStringAsync(Path + $"?type={activity.Type}", ct));
            Assert.Equal(activity.Id, Assert.Single(typed.RootElement.GetProperty("activities").EnumerateArray()).GetProperty("id").GetInt32());
        }
        var details = await reader.GetStringAsync($"{Path}/{scenario}", ct);
        Assert.Contains("Lang dansk", details);
        Assert.Contains("Long English", details);
        Assert.Contains("short", details);
        Assert.DoesNotContain("SECRET-NOTE", details);
        Assert.DoesNotContain("wordpressId", details);
        Assert.DoesNotContain("maxSignups", details);
        Assert.DoesNotContain("briefing", details);
        Assert.DoesNotContain("roomId", details);
        using var detail = JsonDocument.Parse(details);
        var occurrence = Assert.Single(detail.RootElement.GetProperty("activity").GetProperty("occurrences").EnumerateArray());
        Assert.Single(occurrence.GetProperty("additionalBlocks").EnumerateArray());

        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg==");
        async Task Upload(bool isPublic)
        {
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(png), "file", "test.png");
            form.Add(new StringContent("Test"), "altText");
            form.Add(new StringContent(isPublic.ToString()), "isPublic");
            (await editor.PutAsync($"/api/activities/{scenario}/artwork", form, ct)).EnsureSuccessStatusCode();
        }
        await Upload(false);
        Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync($"{Path}/{scenario}/artwork", ct)).StatusCode);
        await Upload(true);
        Assert.Equal(png, await reader.GetByteArrayAsync($"{Path}/{scenario}/artwork", ct));
        var imageResponse = await reader.GetAsync($"{Path}/{scenario}/artwork", ct);
        Assert.True(imageResponse.Headers.CacheControl?.NoStore);
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.GetAsync($"{Path}/{scenario}/artwork", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await publisher.PutAsJsonAsync(publishPath, publish with { Published = false }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync($"{Path}/{scenario}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync($"{Path}/{scenario}/artwork", ct)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await publisher.PutAsJsonAsync(publishPath, publish, ct)).StatusCode);
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var activity = await db.Activities.SingleAsync(a => a.Id == scenario, ct);
            activity.Title = "Changed but not yet approved";
            activity.UpdatedAt = DateTimeOffset.UtcNow.AddSeconds(1);
            await db.SaveChangesAsync(ct);
            Assert.Contains(await db.AuditEntries.Where(row => row.TargetType == "programmePublication").ToListAsync(ct),
                entry => entry.TargetId == $"{scenario}/2027" && entry.Action == "delete");
        }
        Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync($"{Path}/{scenario}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await publisher.PutAsJsonAsync(publishPath, publish, ct)).StatusCode);
        publish = await PublishPayload(scenario);
        Assert.Equal(HttpStatusCode.NoContent, (await publisher.PutAsJsonAsync(publishPath, publish, ct)).StatusCode);
        Assert.Contains("Changed but not yet approved", await reader.GetStringAsync($"{Path}/{scenario}", ct));

        using var futureHost = EnabledHost(key, 2028);
        using var futureReader = futureHost.CreateClient();
        futureReader.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(key));
        Assert.Equal(HttpStatusCode.NotFound, (await futureReader.GetAsync($"{Path}/{scenario}", ct)).StatusCode);

        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var activity = await db.Activities.SingleAsync(a => a.Id == scenario, ct);
            activity.IsHidden = true;
            await db.SaveChangesAsync(ct);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync($"{Path}/{scenario}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync($"{Path}/{scenario}/artwork", ct)).StatusCode);
    }

    private WebApplicationFactory<Program> EnabledHost(RSA key, int festivalYear = 2027) => fixture.Factory.WithWebHostBuilder(builder =>
    {
        builder.UseSetting("ProgrammeAuthentication:Enabled", "true");
        builder.UseSetting("ProgrammeAuthentication:Issuer", Issuer);
        builder.UseSetting("ProgrammeAuthentication:Audience", Audience);
        builder.UseSetting("ProgrammeAuthentication:ClientId", ClientId);
        builder.UseSetting("ProgrammeAuthentication:ServiceAccountSubject", Subject);
        builder.UseSetting("Convention:Start", $"{festivalYear}-03-24");
        builder.ConfigureServices(services =>
        {
            services.PostConfigure<JwtBearerOptions>("ProgrammeKeycloak", options =>
            {
                var config = new OpenIdConnectConfiguration { Issuer = Issuer };
                config.SigningKeys.Add(new RsaSecurityKey(key));
                options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(config);
            });
        });
    });

    private static string Token(RSA key, string issuer = Issuer, string audience = Audience, string client = ClientId,
        string subject = Subject, string scope = "programme:read", int lifetimeSeconds = 120, string tokenType = "Bearer", bool expired = false)
    {
        var now = DateTime.UtcNow.AddSeconds(expired ? -600 : -1);
        var claims = new[]
        {
            new Claim("azp", client), new Claim("sub", subject), new Claim("typ", tokenType), new Claim("scope", scope),
            new Claim("iat", new DateTimeOffset(now).ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture), ClaimValueTypes.Integer64)
        };
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(issuer, audience, claims,
            now, now.AddSeconds(lifetimeSeconds), new SigningCredentials(new RsaSecurityKey(key), SecurityAlgorithms.RsaSha256)));
    }
}
