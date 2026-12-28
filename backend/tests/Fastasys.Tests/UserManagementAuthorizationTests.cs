using Fastasys.Modules.OrganizerAreas.Persistence;
using Fastasys.ApiService.Controllers;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Fastasys.ApiService.Security;
using Fastasys.Tests.testHelpers;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Tests;

public class UserManagementAuthorizationTests(TestWebApplicationFactory factory) : IClassFixture<TestWebApplicationFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly (HttpMethod Method, string Path)[] Endpoints =
    [
        (HttpMethod.Get, "/api/users"),
        (HttpMethod.Post, "/api/admin/access-preview/1234"),
        (HttpMethod.Get, "/api/users/1234"),
        (HttpMethod.Post, "/api/users"),
        (HttpMethod.Put, "/api/users/1234"),
        (HttpMethod.Delete, "/api/users/1234"),
        (HttpMethod.Post, "/api/users/1234/toggle-active"),
        (HttpMethod.Get, "/api/users/privileges"),
        (HttpMethod.Get, "/api/users/roles"),
        (HttpMethod.Post, "/api/users/roles"),
        (HttpMethod.Put, "/api/users/roles/1234"),
        (HttpMethod.Delete, "/api/users/roles/1234"),
        (HttpMethod.Get, "/api/organizer-areas"),
        (HttpMethod.Get, "/api/organizer-areas/people"),
        (HttpMethod.Post, "/api/organizer-areas"),
        (HttpMethod.Put, "/api/organizer-areas/1234"),
        (HttpMethod.Post, "/api/organizer-areas/1234/remove"),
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
    public async Task ACurrentActiveAdministratorCanReadSeededAccountsRolesAndPrivileges()
    {
        await using var seededHost = new TestWebApplicationFactory();
        using (var scope = seededHost.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            await db.Database.EnsureCreatedAsync(Ct);
            DbSeeder.Seed(db);
        }

        using var client = seededHost.CreateClient();
        using var login = await client.PostAsJsonAsync("/api/auth/login", new LoginDto("admin", "admin123"), Ct);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var auth = Assert.IsType<AuthResponseDto>(await login.Content.ReadFromJsonAsync<AuthResponseDto>(Ct));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);

        using var userResponse = await client.GetAsync("/api/users", Ct);
        Assert.Equal(HttpStatusCode.OK, userResponse.StatusCode);
        var users = Assert.IsType<UserDto[]>(await userResponse.Content.ReadFromJsonAsync<UserDto[]>(Ct));
        Assert.Contains(users, user => user.Username == "admin");

        using var roleResponse = await client.GetAsync("/api/users/roles", Ct);
        Assert.Equal(HttpStatusCode.OK, roleResponse.StatusCode);
        var roles = Assert.IsType<RoleDto[]>(await roleResponse.Content.ReadFromJsonAsync<RoleDto[]>(Ct));
        Assert.Contains(roles, role => role.Name == "Admin");

        using var privilegeResponse = await client.GetAsync("/api/users/privileges", Ct);
        Assert.Equal(HttpStatusCode.OK, privilegeResponse.StatusCode);
        var privileges = Assert.IsType<PrivilegeDto[]>(await privilegeResponse.Content.ReadFromJsonAsync<PrivilegeDto[]>(Ct));
        Assert.Contains(privileges, privilege => privilege.Key == "users_view");
        Assert.Contains(privileges, privilege => privilege.Key == "boardgame_view");
    }

    [Fact]
    public async Task PreviewUsesTheTargetForReadsAndNeverForMutationsOrNormalLogin()
    {
        var (admin, actorId) = await AdminClientAsync();
        using var administrator = admin;
        var (other, _) = await AdminClientAsync();
        using var otherAdministrator = other;
        int targetId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var target = new User
            {
                Username = $"preview-target-{Guid.NewGuid():N}",
                PasswordHash = "not-used-to-sign-in",
                IsActive = true,
            };
            db.Users.Add(target);
            await db.SaveChangesAsync(Ct);
            targetId = target.Id;
        }

        using var start = await admin.PostAsJsonAsync($"/api/admin/access-preview/{targetId}", new { }, Ct);
        Assert.Equal(HttpStatusCode.OK, start.StatusCode);
        var grant = (await start.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("ticket").GetString();
        Assert.False(string.IsNullOrWhiteSpace(grant));

        admin.DefaultRequestHeaders.Add(AccessPreview.Header, grant);
        using var who = await admin.GetAsync("/api/auth/me", Ct);
        Assert.Equal(HttpStatusCode.OK, who.StatusCode);
        Assert.True(who.Headers.CacheControl?.NoStore);
        var simulatedIdentity = await who.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(targetId.ToString(), simulatedIdentity.GetProperty("userId").GetString());
        Assert.Empty(simulatedIdentity.GetProperty("roles").EnumerateArray());

        using var profile = await admin.GetAsync("/api/profile", Ct);
        Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
        using var adminOnly = await admin.GetAsync("/api/users", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, adminOnly.StatusCode);
        using var participantSearch = await admin.PostAsJsonAsync("/api/participants/search", new { steps = Array.Empty<object>() }, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, participantSearch.StatusCode);
        using var mutation = await admin.PutAsJsonAsync("/api/profile", new { }, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, mutation.StatusCode);
        using var nestedPreview = await admin.PostAsJsonAsync($"/api/admin/access-preview/{actorId}", new { }, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, nestedPreview.StatusCode);

        otherAdministrator.DefaultRequestHeaders.Add(AccessPreview.Header, grant);
        using var reused = await otherAdministrator.GetAsync("/api/auth/me", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, reused.StatusCode);

        admin.DefaultRequestHeaders.Remove(AccessPreview.Header);
        using var restored = await admin.GetAsync("/api/auth/me", Ct);
        Assert.Equal(actorId.ToString(), (await restored.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("userId").GetString());

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var target = await db.Users.SingleAsync(user => user.Id == targetId, Ct);
            target.IsActive = false;
            await db.SaveChangesAsync(Ct);
        }
        admin.DefaultRequestHeaders.Add(AccessPreview.Header, grant);
        using var revoked = await admin.GetAsync("/api/auth/me", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, revoked.StatusCode);
    }

    [Fact]
    public async Task AdminSavesAllAreaDetailsTogetherAndCanOnlyRemoveUnusedAreas()
    {
        var (client, userId) = await AdminClientAsync();
        using (client)
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<OrganizerAreasDbContext>();
            await db.Database.EnsureCreatedAsync(Ct);
            using var created = await client.PostAsJsonAsync("/api/organizer-areas", new
            {
                nameDanish = "Testområde",
                subcategory = "Økonomi",
                year = 2027,
                hagContacts = new[] { new { userId = (int?)userId, name = (string?)null }, new { userId = (int?)null, name = (string?)"Anden HA" } },
                areaLeads = new[] { new { name = "Uden bruger" } },
            }, Ct);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var id = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetInt32();

            using var used = await client.PostAsJsonAsync($"/api/organizer-areas/{id}/remove",
                new { confirmation = "Testområde", year = 2027 }, Ct);
            Assert.Equal(HttpStatusCode.Conflict, used.StatusCode);

            using var empty = await client.PostAsJsonAsync("/api/organizer-areas", new
            {
                nameDanish = "Tomt område",
                year = 2027,
                hagContacts = Array.Empty<object>(),
                areaLeads = Array.Empty<object>(),
            }, Ct);
            Assert.Equal(HttpStatusCode.Created, empty.StatusCode);
            var emptyId = (await empty.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetInt32();
            using var wrong = await client.PostAsJsonAsync($"/api/organizer-areas/{emptyId}/remove",
                new { confirmation = "Forkert navn", year = 2027 }, Ct);
            Assert.Equal(HttpStatusCode.Conflict, wrong.StatusCode);
            using var removed = await client.PostAsJsonAsync($"/api/organizer-areas/{emptyId}/remove",
                new { confirmation = "Tomt område", year = 2027 }, Ct);
            Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);

            Assert.True((await db.OrganizerAreas.SingleAsync(a => a.Id == emptyId, Ct)).IsArchived);
            var assignment = await db.OrganizerAreaYears.Include(a => a.Contacts).SingleAsync(a => a.AreaId == id && a.Year == 2027, Ct);
            Assert.Equal(2, assignment.Contacts.Count(contact => contact.IsHagContact));
            Assert.Contains(assignment.Contacts, contact => contact.IsHagContact && contact.UserId == userId);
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
                var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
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

    [Fact]
    public async Task HistoryDoesNotRecreateUnchangedRolesAndGrants()
    {
        var (client, actorId) = await AdminClientAsync();
        using (client)
        {
            string suffix = Guid.NewGuid().ToString("N");
            var privileges = new[]
            {
                new Privilege { Name = "Synthetic grant A", Key = "grant_a_" + suffix },
                new Privilege { Name = "Synthetic grant B", Key = "grant_b_" + suffix },
            };
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
                db.Privileges.AddRange(privileges);
                await db.SaveChangesAsync(Ct);
            }

            var roleName = "Test role " + suffix;
            using var roleResponse = await client.PostAsJsonAsync("/api/users/roles",
                new CreateRoleRequestDto(roleName, "", [privileges[0].Id]), Ct);
            roleResponse.EnsureSuccessStatusCode();
            var role = await roleResponse.Content.ReadFromJsonAsync<RoleDto>(Ct);
            Assert.NotNull(role);

            using var userResponse = await client.PostAsJsonAsync("/api/users",
                new CreateUserRequestDto("audit-user-" + suffix, "test-password", "", "Synthetic", "Person", true, [role.Id]), Ct);
            userResponse.EnsureSuccessStatusCode();
            var user = await userResponse.Content.ReadFromJsonAsync<UserDto>(Ct);
            Assert.NotNull(user);

            using var editUser = await client.PutAsJsonAsync($"/api/users/{user.Id}",
                new UpdateUserRequestDto("", "Synthetic", "Person", false, null, [role.Id, role.Id]), Ct);
            editUser.EnsureSuccessStatusCode();

            using var renameRole = await client.PutAsJsonAsync($"/api/users/roles/{role.Id}",
                new UpdateRoleRequestDto(roleName + " renamed", "", [privileges[0].Id]), Ct);
            renameRole.EnsureSuccessStatusCode();

            using var changeGrant = await client.PutAsJsonAsync($"/api/users/roles/{role.Id}",
                new UpdateRoleRequestDto(roleName + " renamed", "", [privileges[1].Id]), Ct);
            changeGrant.EnsureSuccessStatusCode();

            var page = await client.GetFromJsonAsync<LogPage<AuditLogRow>>($"/api/log/audit?actor={actorId}", Ct);
            Assert.NotNull(page);
            var userRole = Assert.Single(page.Items, item => item.TargetType == "userRole");
            Assert.Equal(("create", $"{user.Id}/{role.Id}"), (userRole.Action, userRole.TargetId));
            Assert.Contains(page.Items, item => item.TargetType == "user" && item.Action == "accountStatus");
            var grants = page.Items.Where(item => item.TargetType == "rolePrivilege").ToArray();
            Assert.Equal(3, grants.Length);
            Assert.Contains(grants, item => item.Action == "delete" && item.TargetId == $"{role.Id}/{privileges[0].Id}");
            Assert.Contains(grants, item => item.Action == "create" && item.TargetId == $"{role.Id}/{privileges[1].Id}");
        }
    }


    [Fact]
    public async Task DeletedAccountsLoseExistingSessionAndCannotRefreshAsReplacementWithSameUsername()
    {
        var (admin, actorId) = await AdminClientAsync();
        using (admin)
        {
            var username = $"deleted-{Guid.NewGuid():N}";
            const string password = TestHelper.TestPassword;
            using var created = await admin.PostAsJsonAsync("/api/users",
                new CreateUserRequestDto(username, password, "", "Synthetic", "Person", true, []), Ct);
            created.EnsureSuccessStatusCode();
            var target = await created.Content.ReadFromJsonAsync<UserDto>(Ct);
            Assert.NotNull(target);
            using var loginClient = factory.CreateClient();
            using var login = await loginClient.PostAsJsonAsync("/api/auth/login", new LoginDto(username, password), Ct);
            login.EnsureSuccessStatusCode();
            var auth = Assert.IsType<AuthResponseDto>(await login.Content.ReadFromJsonAsync<AuthResponseDto>(Ct));
            loginClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
            Assert.Equal(HttpStatusCode.OK, (await loginClient.GetAsync("/api/auth/me", Ct)).StatusCode);

            Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"/api/users/{actorId}", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/users/{target.Id}", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/users/{target.Id}", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await loginClient.GetAsync("/api/auth/me", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await loginClient.GetAsync("/api/dashboard", Ct)).StatusCode);
            using var replacement = await admin.PostAsJsonAsync("/api/users",
                new CreateUserRequestDto(username, password, "", "Replacement", "Person", true, []), Ct);
            replacement.EnsureSuccessStatusCode();
            var replacementUser = await replacement.Content.ReadFromJsonAsync<UserDto>(Ct);
            Assert.NotNull(replacementUser);
            Assert.NotEqual(target.Id, replacementUser.Id);
            using var refresh = await loginClient.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenDto(auth.Token, auth.RefreshToken), Ct);
            Assert.Equal(HttpStatusCode.BadRequest, refresh.StatusCode);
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
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        var role = await db.Roles.FirstOrDefaultAsync(role => role.Name == "Admin", Ct) ?? new Role { Name = "Admin" };
        const string password = TestHelper.TestPassword;
        var user = new User
        {
            Username = $"test-admin-{Guid.NewGuid():N}",
            PasswordHash = TestHelper.TestPasswordHash,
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
