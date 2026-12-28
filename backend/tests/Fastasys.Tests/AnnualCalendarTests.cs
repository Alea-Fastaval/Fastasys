using Fastasys.Modules.AnnualCalendar.Contracts;
using Fastasys.Modules.AnnualCalendar.Persistence;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fastasys.ApiService;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Fastasys.Tests.testHelpers;

namespace Fastasys.Tests;

public sealed class AnnualCalendarTests
{
    [PostgresFact]
    public async Task AdminEditsTheActiveSeasonAndAnonymousReadersSeeOnlyPublishedDates()
    {
        const string password = "annual-calendar-local-only";
        const string path = "/api/annual-calendar";
        const string publicPath = "/api/public/annual-calendar";
        var ct = TestContext.Current.CancellationToken;
        await using var testDb = await PostgresTestDatabase.CreateMigratedAsync(ct);
        await using var db = new FastasysDbContext(testDb.Options);
        var admin = new User
        {
            Username = "calendar-admin",
            Email = "admin@example.invalid",
            PasswordHash = TestHelper.GetSeedPasswordHash(password),
            UserRoles = [new UserRole { Role = new Role { Name = "Admin" } }],
        };
        var staff = new User
        {
            Username = "calendar-staff",
            Email = "staff@example.invalid",
            PasswordHash = TestHelper.GetSeedPasswordHash(password),
        };
        db.AddRange(admin, staff);
        var old = new AnnualCalendarEntry
        {
            Year = 2026,
            TitleDa = "Past season",
            Category = "deadline",
            StartDate = new DateOnly(2026, 1, 16),
            IsPublic = true,
            Stamp = Guid.NewGuid(),
        };
        await db.SaveChangesAsync(ct);
        await using (var calendar = new AnnualCalendarDbContext(testDb.CalendarOptions))
        {
            calendar.AnnualCalendarEntries.Add(old);
            await calendar.SaveChangesAsync(ct);
        }

        await using var app = new CalendarFactory(db.Database.GetConnectionString()!);
        using var guest = app.CreateClient();
        using var editor = await Login(admin.Username);
        using var organizer = await Login(staff.Username);
        var input = new AnnualCalendarInput(2027, "Tilmelding åbner", "Registration opens",
            null, null, "signup", new DateOnly(2027, 2, 1), null, new TimeOnly(12, 0));
        await HasStatus(await guest.GetAsync(path, ct), HttpStatusCode.Unauthorized);
        await HasStatus(await organizer.PostAsJsonAsync(path, input, ct), HttpStatusCode.Forbidden);
        await HasStatus(await editor.PostAsJsonAsync(path, input with { Year = 2026 }, ct), HttpStatusCode.Conflict);
        await HasStatus(await editor.PostAsJsonAsync(path, input with { EndDate = new DateOnly(2027, 1, 31) }, ct), HttpStatusCode.BadRequest);
        var draft = await Ok(await editor.PostAsJsonAsync(path, input, ct));
        Assert.False(draft.GetProperty("isPublic").GetBoolean());
        var id = draft.GetProperty("id").GetInt32();
        var adminList = await Ok(await editor.GetAsync(path, ct));
        Assert.Equal(id, Assert.Single(adminList.GetProperty("entries").EnumerateArray()).GetProperty("id").GetInt32());
        var before = await Public();
        Assert.Equal(2027, before.GetProperty("year").GetInt32());
        Assert.Equal("2026-12-15", before.GetProperty("today").GetString()); // Copenhagen is already the next day.
        Assert.Empty(before.GetProperty("entries").EnumerateArray());

        var published = await Ok(await editor.PutAsJsonAsync($"{path}/{id}", input with
        {
            TitleDa = "Tilmeldingen åbner",
            IsPublic = true,
            Stamp = Stamp(draft),
        }, ct));
        var entry = Assert.Single((await Public()).GetProperty("entries").EnumerateArray());
        Assert.Equal("Tilmeldingen åbner", entry.GetProperty("titleDa").GetString());
        Assert.Equal("Registration opens", entry.GetProperty("titleEn").GetString());
        Assert.Equal("2027-02-01", entry.GetProperty("startDate").GetString());
        Assert.Equal("12:00:00", entry.GetProperty("startTime").GetString());
        Assert.False(entry.TryGetProperty("stamp", out _));
        Assert.False(entry.TryGetProperty("isPublic", out _));
        await HasStatus(await editor.DeleteAsync($"{path}/{id}?stamp={Stamp(draft)}", ct), HttpStatusCode.Conflict);

        var unpublished = await Ok(await editor.PutAsJsonAsync($"{path}/{id}", input with { Stamp = Stamp(published) }, ct));
        Assert.Empty((await Public()).GetProperty("entries").EnumerateArray());
        await HasStatus(await editor.DeleteAsync($"{path}/{id}?stamp={Stamp(unpublished)}", ct), HttpStatusCode.NoContent);
        Assert.Empty((await Ok(await editor.GetAsync(path, ct))).GetProperty("entries").EnumerateArray());

        // A saved convention date, rather than a second calendar setting, selects both projections.
        var settings = await db.SignupSettings.SingleOrDefaultAsync(row => row.Id == SignupSettings.SingletonId, ct);
        if (settings is null)
        {
            settings = new SignupSettings();
            db.SignupSettings.Add(settings);
        }
        settings.DatesRevision = 1;
        settings.ConventionStart = new DateOnly(2026, 3, 25);
        await db.SaveChangesAsync(ct);
        var previousSeason = await Public();
        Assert.Equal(2026, previousSeason.GetProperty("year").GetInt32());
        Assert.Equal(old.Id, Assert.Single(previousSeason.GetProperty("entries").EnumerateArray()).GetProperty("id").GetInt32());
        var previousAdmin = await Ok(await editor.GetAsync(path, ct));
        Assert.Equal(2026, previousAdmin.GetProperty("year").GetInt32());
        Assert.Equal(old.Id, Assert.Single(previousAdmin.GetProperty("entries").EnumerateArray()).GetProperty("id").GetInt32());
        await HasStatus(await editor.PostAsJsonAsync(path, input, ct), HttpStatusCode.Conflict);

        db.UserRoles.RemoveRange(await db.UserRoles.Where(x => x.UserId == admin.Id).ToArrayAsync(ct));
        await db.SaveChangesAsync(ct);
        await HasStatus(await editor.PostAsJsonAsync(path, input, ct), HttpStatusCode.Forbidden);

        async Task<HttpClient> Login(string name)
        {
            var client = app.CreateClient();
            var auth = await Ok(await client.PostAsJsonAsync("/api/auth/login", new LoginDto(name, password), ct));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.GetProperty("token").GetString());
            return client;
        }

        Task<JsonElement> Public() => ReadPublic();

        async Task<JsonElement> ReadPublic() => await Ok(await guest.GetAsync(publicPath, ct));

        async Task<JsonElement> Ok(HttpResponseMessage response)
        {
            using (response)
            {
                var body = await response.Content.ReadAsStringAsync(ct);
                Assert.True(response.IsSuccessStatusCode, $"{response.RequestMessage?.RequestUri}: {(int)response.StatusCode} {body}");
                using var doc = JsonDocument.Parse(body);
                return doc.RootElement.Clone();
            }
        }

        static Guid Stamp(JsonElement item) => item.GetProperty("stamp").GetGuid();

        static async Task HasStatus(HttpResponseMessage response, HttpStatusCode expected)
        {
            using (response)
                Assert.True(response.StatusCode == expected,
                    $"Expected {expected}, got {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        }
    }

    private sealed class CalendarFactory(string connectionString) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Acceptance");
            builder.UseSetting("ConnectionStrings:DefaultConnection", connectionString);
            builder.UseSetting("Convention:Start", "2027-03-24");
            builder.ConfigureServices(services =>
                services.AddSingleton<TimeProvider>(new FixedClock(new DateTimeOffset(2026, 12, 14, 23, 30, 0, TimeSpan.Zero))));
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
