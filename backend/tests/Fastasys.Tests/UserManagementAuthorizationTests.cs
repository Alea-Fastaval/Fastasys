using System.Net;
using System.Net.Http.Headers;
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
