using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fastasys.ApiService;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Tests;

public sealed class ScopedBudgetRolesTests
{
    [PostgresFact]
    public async Task BudgetRolesAllowTheirOwnAreaAndKeepHagAndAleaSeparate()
    {
        const string password = "local-test-password";
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var db = new FastasysDbContext(database.Options);
        await db.Database.MigrateAsync(ct);
        var area = new OrganizerArea { NameDanish = "FastaQuests" };
        var other = new OrganizerArea { NameDanish = "Other area" };
        db.AddRange(area, other);
        var lead = await AddUser("lead", "FastaQuest Områdeansvarlig");
        var organizer = await AddUser("organizer", "FastaQuest Arrangør");
        var unassigned = await AddUser("unassigned", "FastaQuest Arrangør");
        await AddUser("hag", "HAG");
        var adminRole = new Role { Name = "Admin" };
        db.Roles.Add(adminRole);
        await db.SaveChangesAsync(ct);
        await AddUser("admin", "Admin");
        // Even with the edit privilege, an organizer assignment is not an area-lead assignment.
        var editRole = await db.Roles.SingleAsync(x => x.Name == "FastaQuest Områdeansvarlig", ct);
        db.UserRoles.Add(new UserRole { RoleId = editRole.Id, UserId = organizer.Id });
        await db.SaveChangesAsync(ct);

        await using var app = new LocalFactory(db.Database.GetConnectionString()!);
        using var edit = await Client("lead");
        using var read = await Client("organizer");
        using var review = await Client("hag");
        using var none = await Client("unassigned");
        using var admin = await Client("admin");
        var areaUrl = $"/api/organizer-areas/{area.Id}";
        var memberships = new OrganizerAreaInput("FastaQuests", null, null, null, [], [new(lead.Id, null)], null, 2027, [organizer.Id]);
        await Ok(await admin.PutAsJsonAsync(areaUrl, memberships, ct));
        var result = await Ok(await admin.GetAsync("/api/organizer-areas", ct));
        var assignment = result.GetProperty("rows").EnumerateArray()
            .Single(x => x.GetProperty("area").GetProperty("id").GetInt32() == area.Id).GetProperty("assignment");
        Assert.Equal(organizer.Id, Assert.Single(assignment.GetProperty("organizers").EnumerateArray()).GetProperty("userId").GetInt32());
        Assert.Equal(lead.Id, Assert.Single(assignment.GetProperty("areaLeads").EnumerateArray()).GetProperty("userId").GetInt32());

        var url = $"/api/economy/budgets/2027/{area.Id}";
        var line = new BudgetLine(Guid.NewGuid(), "FastaQuests", "Test line", "expense", 1, 200m, "required", null);
        var draft = await Ok(await edit.PutAsJsonAsync(url, new BudgetCommand(null, "save", [line], null), ct));
        await ReaderSees("draft");

        var target = await Ok(await admin.GetAsync($"/api/users/{organizer.Id}/access-preview", ct));
        Assert.Equal(organizer.Username, target.GetProperty("username").GetString());
        Assert.False(target.TryGetProperty("email", out _));
        Assert.False(target.TryGetProperty("token", out _));

        var readerPreview = $"/api/users/{organizer.Id}/access-preview/budgets/2027";
        var leadPreview = $"/api/users/{lead.Id}/access-preview/budgets/2027";
        var visible = await Ok(await admin.GetAsync(readerPreview, ct));
        Assert.Equal(area.Id, Assert.Single(visible.EnumerateArray()).GetProperty("scope").GetProperty("id").GetInt32());
        var readerDetail = await Ok(await admin.GetAsync($"{readerPreview}/{area.Id}", ct));
        Assert.False(readerDetail.GetProperty("canDraft").GetBoolean());
        var leadDetail = await Ok(await admin.GetAsync($"{leadPreview}/{area.Id}", ct));
        Assert.True(leadDetail.GetProperty("canDraft").GetBoolean());
        await Status(await admin.GetAsync($"{readerPreview}/{other.Id}", ct), HttpStatusCode.Forbidden);
        await Status(await admin.GetAsync($"{readerPreview}/0", ct), HttpStatusCode.Forbidden);
        await Status(await read.GetAsync($"{leadPreview}/{area.Id}", ct), HttpStatusCode.Forbidden);
        await Status(
            await admin.PutAsJsonAsync($"{leadPreview}/{area.Id}", new BudgetCommand(Stamp(draft), "submit", [line], null), ct),
            HttpStatusCode.MethodNotAllowed
        );
        await ReaderSees("draft");
        Assert.Equal(area.Id, Assert.Single((await Ok(await read.GetAsync("/api/economy/budgets/2027", ct))).EnumerateArray())
            .GetProperty("scope").GetProperty("id").GetInt32());
        await Status(await read.GetAsync($"/api/economy/budgets/2027/{other.Id}", ct), HttpStatusCode.Forbidden);
        await Status(await read.GetAsync($"/api/economy/budgets/2026/{area.Id}", ct), HttpStatusCode.Forbidden);
        await Status(await read.GetAsync("/api/economy/budgets/2027/0", ct), HttpStatusCode.Forbidden);
        await Status(await none.GetAsync(url, ct), HttpStatusCode.Forbidden);
        await Status(await read.PutAsJsonAsync(url, new BudgetCommand(Stamp(draft), "save", [line], null), ct), HttpStatusCode.Forbidden);
        await Status(await read.PutAsJsonAsync(url, new BudgetCommand(Stamp(draft), "submit", [line], null), ct), HttpStatusCode.Forbidden);
        var submitted = await Ok(await edit.PutAsJsonAsync(url, new BudgetCommand(Stamp(draft), "submit", [line], null), ct));
        await ReaderSees("submitted");
        await Status(await edit.PutAsJsonAsync(url, new BudgetCommand(Stamp(submitted), "approve", null, null), ct), HttpStatusCode.Forbidden);
        await Status(await read.PutAsJsonAsync(url, new BudgetCommand(Stamp(submitted), "approve", null, null), ct), HttpStatusCode.Forbidden);
        await Ok(await review.PutAsJsonAsync(url, new BudgetCommand(Stamp(submitted), "approve", null, null), ct));
        await ReaderSees("approved");
        await Ok(await review.GetAsync($"/api/economy/budgets/2027/{other.Id}", ct));
        await Ok(await review.GetAsync("/api/economy/overview", ct));
        await Status(await read.GetAsync("/api/economy/overview", ct), HttpStatusCode.Forbidden);
        await Status(await review.GetAsync("/api/participants/9876/bank-payments", ct), HttpStatusCode.Forbidden);
        await Status(await review.GetAsync("/api/economy/receipts/2027", ct), HttpStatusCode.Forbidden);

        await Ok(await admin.PutAsJsonAsync(areaUrl, memberships with { OrganizerUserIds = [] }, ct));
        await Status(await read.GetAsync(url, ct), HttpStatusCode.Forbidden);
        await Status(await admin.GetAsync($"{readerPreview}/{area.Id}", ct), HttpStatusCode.Forbidden);

        async Task ReaderSees(string stage)
        {
            var current = await Ok(await read.GetAsync(url, ct));
            Assert.Equal(stage, current.GetProperty("stage").GetString());
            Assert.False(current.GetProperty("canDraft").GetBoolean());
            Assert.False(current.GetProperty("canReview").GetBoolean());
            Assert.Equal(line.Id, Assert.Single(current.GetProperty("lines").EnumerateArray()).GetProperty("id").GetGuid());
        }

        async Task<User> AddUser(string name, string roleName)
        {
            var roleId = await db.Roles.Where(x => x.Name == roleName).Select(x => x.Id).SingleAsync(ct);
            var user = new User
            {
                Username = name,
                Email = name + "@example.test",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(password),
                UserRoles = [new UserRole { RoleId = roleId }],
            };
            db.Users.Add(user);
            await db.SaveChangesAsync(ct);
            return user;
        }

        async Task<HttpClient> Client(string name)
        {
            var client = app.CreateClient();
            var response = await Ok(await client.PostAsJsonAsync("/api/auth/login", new LoginDto(name, password), ct));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", response.GetProperty("token").GetString());
            return client;
        }

        async Task<JsonElement> Ok(HttpResponseMessage response)
        {
            using (response)
            {
                var body = await response.Content.ReadAsStringAsync(ct);
                Assert.True(response.IsSuccessStatusCode, $"{response.RequestMessage?.RequestUri}: {(int)response.StatusCode} {body}");
                using var json = JsonDocument.Parse(body);
                return json.RootElement.Clone();
            }
        }

        static async Task Status(HttpResponseMessage response, HttpStatusCode expected)
        {
            using (response)
                Assert.True(response.StatusCode == expected,
                    $"{response.RequestMessage?.RequestUri}: expected {expected}, got {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        }

        static Guid Stamp(JsonElement item) => item.GetProperty("stamp").GetGuid();
    }

    private sealed class LocalFactory(string connectionString) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Acceptance");
            builder.UseSetting("ConnectionStrings:DefaultConnection", connectionString);
            builder.UseSetting("Convention:Start", "2027-03-24");
        }
    }
}
