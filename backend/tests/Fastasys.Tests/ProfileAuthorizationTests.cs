using System.Net.Http.Json;
using Fastasys.ApiService.Controllers;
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
}
