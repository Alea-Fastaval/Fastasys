using Fastasys.ApiService.Modules.Voting.Boardgames;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Fastasys.Tests.testHelpers;
using Microsoft.Extensions.Configuration;

namespace Fastasys.Tests;

public class BoardgameVotingTests(TestWebApplicationFactory factory) : IClassFixture<TestWebApplicationFactory>
{
    private const string Url = "/api/boardgame-voting/results";
    private const string SnapshotPath = "BoardgameVoting:SnapshotPath";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private IConfiguration Config => factory.Services.GetRequiredService<IConfiguration>();

    [Fact]
    public async Task ResultsAreLimitedToTheirOwnReadPrivilegeAndAdmin()
    {
        Config[SnapshotPath] = null;
        using var anonymous = factory.CreateClient();
        using var activityEditor = await new TestHelper(factory).CreateClientWithPrivilegeAsync("activity_edit");
        using var scenarioJury = await new TestHelper(factory).CreateClientWithPrivilegeAsync("scenario_vote_jury");
        using var viewer = await new TestHelper(factory).CreateClientWithPrivilegeAsync("boardgame_vote_view");

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Url, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await activityEditor.GetAsync(Url, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await scenarioJury.GetAsync(Url, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync("/api/activities", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync("/api/scenario-voting/results", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await scenarioJury.GetAsync("/api/scenario-voting/results", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await scenarioJury.GetAsync("/api/scenario-voting/sessions", Ct)).StatusCode);
        var results = Assert.IsType<BoardgameVotingResults>(await viewer.GetFromJsonAsync<BoardgameVotingResults>(Url, Ct));
        Assert.Null(results.Year);
        Assert.Empty(results.Rows);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await viewer.PostAsJsonAsync(Url, new { }, Ct)).StatusCode);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        var user = new User
        {
            Username = $"boardgame-admin-{Guid.NewGuid():N}",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("test-password"),
            IsActive = true,
        };
        user.UserRoles.Add(new UserRole { Role = new Role { Name = "Admin" } });
        db.Users.Add(user);
        await db.SaveChangesAsync(Ct);
        var auth = await scope.ServiceProvider.GetRequiredService<IAuthService>().LoginAsync(new(user.Username, "test-password"));
        using var admin = factory.CreateClient();
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.Token);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(Url, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/scenario-voting/results", Ct)).StatusCode);
    }

    [Fact]
    public async Task ResultsTransferPreferencesAndOnlyExposeTheAggregate()
    {
        await WithSnapshot(
            """
            {
              "year": 2026,
              "games": [
                { "id": 11, "title": "Komet" }, { "id": 12, "title": "Egern" },
                { "id": 13, "title": "Kort" }, { "id": 14, "title": "Ekko" }
              ],
              "ballots": [[11, 12], [11], [11], [12], [12], [13, 12], [13, 12]]
            }
            """,
            async client =>
            {
                using var response = await client.GetAsync(Url, Ct);
                response.EnsureSuccessStatusCode();
                Assert.True(response.Headers.CacheControl?.NoStore);
                var json = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
                Assert.Equal(["year", "ballotCount", "rows"], json.EnumerateObject().Select(field => field.Name));
                Assert.Equal(7, json.GetProperty("ballotCount").GetInt32());
                var rows = json.GetProperty("rows").EnumerateArray().ToArray();
                Assert.Equal([12, 11, 13, 14], rows.Select(row => row.GetProperty("gameId").GetInt32()));
                Assert.Equal([1, 2, 3, 4], rows.Select(row => row.GetProperty("place").GetInt32()));
                Assert.Equal(2, rows[0].GetProperty("firstPreferences").GetInt32());
                Assert.Equal(5, rows[0].GetProperty("ballotAppearances").GetInt32());
                Assert.Equal(["gameId", "title", "place", "firstPreferences", "ballotAppearances"],
                    rows[0].EnumerateObject().Select(field => field.Name));
            }
        );
    }

    [Fact]
    public async Task AnEnrolledEditionWithoutVotesHasNoWinner()
    {
        await WithSnapshot(
            """{"year":2026,"games":[{"id":11,"title":"Komet"}],"ballots":[]}""",
            async client =>
            {
                var response = Assert.IsType<BoardgameVotingResults>(
                    await client.GetFromJsonAsync<BoardgameVotingResults>(Url, Ct)
                );
                Assert.Equal(2026, response.Year);
                Assert.Equal(0, response.BallotCount);
                Assert.Null(Assert.Single(response.Rows).Place);
            }
        );
    }

    [Theory]
    [InlineData("""{"year":2026,"games":[{"id":11,"title":"Komet"}],"ballots":[[999]]}""")]
    [InlineData("""{"year":2026,"games":[{"id":11,"title":"Komet"}],"ballots":[[11,11]]}""")]
    [InlineData("""{"year":2026,"games":[],"ballots":[],"participantIds":[12345]}""")]
    public async Task RejectsInvalidSnapshotsWithoutDisclosingTheirData(string snapshot)
    {
        await WithSnapshot(
            snapshot,
            async client =>
            {
                using var response = await client.GetAsync(Url, Ct);
                Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
                Assert.DoesNotContain("participantIds", await response.Content.ReadAsStringAsync(Ct));
            }
        );
    }

    private async Task WithSnapshot(string json, Func<HttpClient, Task> test)
    {
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, json, Ct);
            Config[SnapshotPath] = path;
            using var viewer = await new TestHelper(factory).CreateClientWithPrivilegeAsync("boardgame_vote_view");
            await test(viewer);
        }
        finally
        {
            Config[SnapshotPath] = null;
            File.Delete(path);
        }
    }
}
