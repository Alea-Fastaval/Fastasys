using System.Net.Http.Headers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;

namespace Fastasys.Tests.testHelpers;

public class TestHelper
{

    internal const string TestPassword = "test-password";
    // Generate one default-strength salted hash for the fixed, disposable test-only
    // password. AuthService still verifies every login and emits a real JWT.
    internal static readonly string TestPasswordHash = BCrypt.Net.BCrypt.HashPassword(TestPassword);
    private readonly TestWebApplicationFactory _factory;
    public TestHelper(TestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    public async Task<HttpClient> CreateClientWithPrivilegeAsync(string privilegeKey)
    {
        return await CreateClientWithPrivilegeAsync([privilegeKey]);
    }

    public async Task<HttpClient> CreateClientWithPrivilegeAsync(string[] privilegeKeys)
    {
        var suffix = Guid.NewGuid().ToString("N");
        const string password = TestPassword;

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var role = new Role { Name = $"role-{suffix}" };
            foreach (var privilegeKey in privilegeKeys)
            {
                role
                .RolePrivileges
                .Add(new RolePrivilege
                {
                    Privilege = new Privilege
                    {
                        Name = privilegeKey,
                        Key = privilegeKey
                    }
                });
            }
            var user = new User
            {
                Username = $"user-{suffix}",
                PasswordHash = TestPasswordHash,
                Email = $"{suffix}@example.invalid",
                IsActive = true
            };
            user.UserRoles.Add(new UserRole { Role = role });
            db.Users.Add(user);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        using var loginScope = _factory.Services.CreateScope();
        var auth = await loginScope.ServiceProvider.GetRequiredService<IAuthService>()
            .LoginAsync(new LoginDto($"user-{suffix}", password));
        Assert.NotNull(auth);

        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        return client;
    }

}
