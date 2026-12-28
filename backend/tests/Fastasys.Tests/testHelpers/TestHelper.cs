using Fastasys.ApiService;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Collections.Concurrent;
using System.Net.Http.Headers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;

namespace Fastasys.Tests.testHelpers;

public class TestHelper
{
    internal const string TestPassword = "test-password";
    // Share only immutable, default-strength hashes for fixed synthetic seed passwords.
    // Different passwords use different hashes. Real verification, user identities and tokens remain independent.
    private static readonly ConcurrentDictionary<string, Lazy<string>> SeedPasswordHashes = new(StringComparer.Ordinal);

    internal static string GetSeedPasswordHash(string password) =>
        SeedPasswordHashes.GetOrAdd(password, value => new Lazy<string>(() => BCrypt.Net.BCrypt.HashPassword(value))).Value;

    internal static string TestPasswordHash => GetSeedPasswordHash(TestPassword);
    private readonly WebApplicationFactory<Program> _factory;
    public TestHelper(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    public Task<HttpClient> CreateClientWithPrivilegeAsync(string privilegeKey) =>
        CreateClientWithPrivilegeAsync([privilegeKey]);

    public Task<HttpClient> CreateClientWithPrivilegeAsync(string[] privilegeKeys) =>
        CreateStaffClientAsync(privilegeKeys, false, TestPassword);

    internal Task<HttpClient> CreateClientAsync(string? privilegeKey, bool admin = false, string password = "password") =>
        privilegeKey is null
            ? Task.FromResult(_factory.CreateClient())
            : CreateStaffClientAsync([privilegeKey], admin, password);

    internal Task<HttpClient> CreateAdminClientAsync() => CreateStaffClientAsync([], true, TestPassword);

    private async Task<HttpClient> CreateStaffClientAsync(string[] privilegeKeys, bool admin, string password)
    {
        var suffix = Guid.NewGuid().ToString("N");

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var role = new Role { Name = admin ? "Admin" : $"role-{suffix}" };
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
                PasswordHash = GetSeedPasswordHash(password),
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
