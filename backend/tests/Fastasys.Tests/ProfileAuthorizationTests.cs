using System.Net.Http.Json;
using System.Text.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Services;
using Fastasys.Tests.testHelpers;

namespace Fastasys.Tests;

public class ProfileAuthorizationTests(TestWebApplicationFactory factory) : IClassFixture<TestWebApplicationFactory>
{
    [Fact]
    public async Task ProfileRequiresSignIn()
    {
        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/profile", ct)).StatusCode);
        var response = await client.PutAsJsonAsync("/api/profile", new UserProfileDto("Ada", "Lovelace", "ada@example.com"), ct);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var passwordResponse = await client.PutAsJsonAsync("/api/profile/password", new ChangePasswordDto("old", "new"), ct);
        Assert.Equal(HttpStatusCode.Unauthorized, passwordResponse.StatusCode);
    }

    [Fact]
    public async Task UpdatesOnlyTheSignedInUsersProfile()
    {
        var helper = new TestHelper(factory);
        using var client = await helper.CreateClientWithPrivilegeAsync([]);
        using var otherClient = await helper.CreateClientWithPrivilegeAsync([]);
        var ct = TestContext.Current.CancellationToken;
        var otherProfile = await otherClient.GetFromJsonAsync<UserProfileDto>("/api/profile", ct);
        var profile = new UserProfileDto("Ada", "Lovelace", "ada@example.com");

        var response = await client.PutAsJsonAsync("/api/profile", profile, ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(profile, await client.GetFromJsonAsync<UserProfileDto>("/api/profile", ct));
        Assert.Equal(otherProfile, await otherClient.GetFromJsonAsync<UserProfileDto>("/api/profile", ct));
    }

    [Fact]
    public async Task ChangingPasswordRequiresTheCurrentPasswordAndUpdatesTheNextLogin()
    {
        var helper = new TestHelper(factory);
        using var client = await helper.CreateClientWithPrivilegeAsync([]);
        var ct = TestContext.Current.CancellationToken;
        var identity = await client.GetFromJsonAsync<JsonElement>("/api/auth/me", ct);
        var username = identity.GetProperty("username").GetString()!;
        const string currentPassword = "test-password";
        const string newPassword = "new-password";

        var rejected = await client.PutAsJsonAsync("/api/profile/password", new ChangePasswordDto("incorrect", newPassword), ct);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);

        var changed = await client.PutAsJsonAsync("/api/profile/password", new ChangePasswordDto(currentPassword, newPassword), ct);
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);

        var oldLogin = await client.PostAsJsonAsync("/api/auth/login", new LoginDto(username, currentPassword), ct);
        Assert.Equal(HttpStatusCode.Unauthorized, oldLogin.StatusCode);
        var newLogin = await client.PostAsJsonAsync("/api/auth/login", new LoginDto(username, newPassword), ct);
        Assert.Equal(HttpStatusCode.OK, newLogin.StatusCode);
    }
}
