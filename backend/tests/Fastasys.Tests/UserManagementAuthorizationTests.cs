using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Fastasys.Tests.testHelpers;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Tests;

public class UserManagementAuthorizationTests(TestWebApplicationFactory factory) : IClassFixture<TestWebApplicationFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly (HttpMethod Method, string Path)[] Endpoints =
    [
        (HttpMethod.Get, "/api/users"),
        (HttpMethod.Get, "/api/users/1234"),
        (HttpMethod.Post, "/api/users"),
        (HttpMethod.Put, "/api/users/1234"),
        (HttpMethod.Post, "/api/users/1234/toggle-active"),
        (HttpMethod.Get, "/api/users/privileges"),
        (HttpMethod.Get, "/api/users/roles"),
        (HttpMethod.Post, "/api/users/roles"),
        (HttpMethod.Put, "/api/users/roles/1234"),
        (HttpMethod.Delete, "/api/users/roles/1234"),
        (HttpMethod.Get, "/api/organizer-areas?year=2027"),
        (HttpMethod.Get, "/api/organizer-areas/people"),
        (HttpMethod.Post, "/api/organizer-areas"),
        (HttpMethod.Put, "/api/organizer-areas/1234"),
        (HttpMethod.Put, "/api/organizer-areas/1234/archive?archived=true"),
        (HttpMethod.Put, "/api/organizer-areas/1234/years/2027"),
    ];

    [Fact]
    public async Task AccountAndPermissionAdministrationRequiresSignIn()
    {
        using var client = factory.CreateClient();
        await AssertAdministrationDenied(client, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task OtherStaffPrivilegesDoNotGrantAccountAdministrationOrRemoveSelfService()
    {
        using var client = await new TestHelper(factory).CreateClientWithPrivilegeAsync(
            ["participant_edit", "role_view", "role_edit", "role_user_edit", "users_view", "user_edit"]
        );
        await AssertAdministrationDenied(client, HttpStatusCode.Forbidden);

        using var profile = await client.GetAsync("/api/profile", Ct);
        Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
    }

    [Fact]
    public async Task ACurrentActiveAdministratorCanReadAccountsRolesAndPrivileges()
    {
        var (client, _) = await AdminClientAsync();
        using (client)
        {
            foreach (var path in new[] { "/api/users", "/api/users/roles", "/api/users/privileges" })
            {
                using var response = await client.GetAsync(path, Ct);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }
        }
    }

    [Fact]
    public async Task AdminCanCreateAssignAndArchiveAnOrganizerAreaWithoutDeletingItsHistory()
    {
        using (var seedScope = factory.Services.CreateScope())
        {
            var seedDb = seedScope.ServiceProvider.GetRequiredService<InfosysDbContext>();
            var reserved = new[] { OrganizerArea.ScenarioAuthorId, OrganizerArea.BoardGameDesignerId };
            foreach (var reservedId in reserved)
            {
                if (!await seedDb.OrganizerAreas.AnyAsync(area => area.Id == reservedId, Ct))
                    seedDb.OrganizerAreas.Add(new OrganizerArea { Id = reservedId, NameDanish = $"System {reservedId}" });
            }
            await seedDb.SaveChangesAsync(Ct);
        }

        var (client, userId) = await AdminClientAsync();
        using (client)
        {
            using var created = await client.PostAsJsonAsync(
                "/api/organizer-areas",
                new { nameDanish = "Testområde", subcategory = "Økonomi" },
                Ct
            );
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var id = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetInt32();

            using var assigned = await client.PutAsJsonAsync(
                $"/api/organizer-areas/{id}/years/2027",
                new
                {
                    hagContacts = new[] { new { userId = (int?)userId, name = (string?)null }, new { userId = (int?)null, name = (string?)"Anden HA" } },
                    areaLeads = new[] { new { name = "Uden bruger" } },
                    budgetSubmitted = true,
                },
                Ct
            );
            Assert.Equal(HttpStatusCode.OK, assigned.StatusCode);

            using var archived = await client.PutAsync($"/api/organizer-areas/{id}/archive?archived=true", null, Ct);
            Assert.Equal(HttpStatusCode.NoContent, archived.StatusCode);
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<InfosysDbContext>();
            var area = await db.OrganizerAreas.SingleAsync(a => a.Id == id, Ct);
            Assert.True(area.IsArchived);
            var assignment = await db.OrganizerAreaYears.Include(a => a.Contacts).SingleAsync(a => a.AreaId == id && a.Year == 2027, Ct);
            Assert.Equal(2, assignment.Contacts.Count(contact => contact.IsHagContact));
            Assert.Contains(assignment.Contacts, contact => contact.IsHagContact && contact.UserId == userId);
            Assert.Contains(assignment.Contacts, contact => contact.IsHagContact && contact.Name == "Anden HA");
            Assert.True(assignment.BudgetSubmitted);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASessionCannotKeepAdministrationAfterTheAccountOrRoleIsRevoked(bool disableAccount)
    {
        var (client, userId) = await AdminClientAsync();
        using (client)
        {
            using var initial = await client.GetAsync("/api/users/roles", Ct);
            Assert.Equal(HttpStatusCode.OK, initial.StatusCode);

            // Model a legitimate administrative change to the test account while its access token is still valid.
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<InfosysDbContext>();
                if (disableAccount)
                {
                    var user = await db.Users.FindAsync([userId], Ct);
                    Assert.NotNull(user);
                    user.IsActive = false;
                }
                else
                {
                    var roles = await db.UserRoles.Where(assignment => assignment.UserId == userId).ToListAsync(Ct);
                    db.UserRoles.RemoveRange(roles);
                }
                await db.SaveChangesAsync(Ct);
            }

            using var denied = await client.GetAsync("/api/users/roles", Ct);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }
    }

    private static async Task AssertAdministrationDenied(HttpClient client, HttpStatusCode status)
    {
        foreach (var (method, path) in Endpoints)
        {
            using var request = new HttpRequestMessage(method, path);
            using var result = await client.SendAsync(request, Ct);
            Assert.Equal(status, result.StatusCode);
        }
    }

    private async Task<(HttpClient Client, int UserId)> AdminClientAsync()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InfosysDbContext>();
        var role = await db.Roles.FirstOrDefaultAsync(role => role.Name == "Admin", Ct) ?? new Role { Name = "Admin" };
        const string password = "test-password";
        var user = new User
        {
            Username = $"test-admin-{Guid.NewGuid():N}",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(password),
            IsActive = true,
        };
        user.UserRoles.Add(new UserRole { Role = role });
        db.Users.Add(user);
        await db.SaveChangesAsync(Ct);

        var auth = await scope.ServiceProvider.GetRequiredService<IAuthService>().LoginAsync(new(user.Username, password));
        Assert.NotNull(auth);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        return (client, user.Id);
    }
}
