using Fastasys.Modules.Voting.Contracts;
using Fastasys.ApiService.Modules.Voting.Scenario;
using System.Net.Http.Json;
using Fastasys.Tests.testHelpers;

namespace Fastasys.Tests;

public sealed class ScenarioVotingAccessTests(TestWebApplicationFactory factory)
    : IClassFixture<TestWebApplicationFactory>
{
    [Theory]
    [InlineData(ScenarioVotingController.JudgePrivilege, HttpStatusCode.OK)]
    [InlineData("activity_edit", HttpStatusCode.Forbidden)]
    public async Task JuryCanReadAggregatesButOnlyAdminsCanIssueBallots(string privilege, HttpStatusCode expected)
    {
        using var client = await new TestHelper(factory).CreateClientWithPrivilegeAsync(privilege);
        var ct = TestContext.Current.CancellationToken;

        using var results = await client.GetAsync("/api/scenario-voting/results", ct);
        using var sessions = await client.GetAsync("/api/scenario-voting/sessions", ct);
        using var issue = await client.PostAsJsonAsync(
            "/api/scenario-voting/issue",
            new IssueScenarioBallots(1, 1, new DateTimeOffset(2027, 3, 26, 12, 0, 0, TimeSpan.Zero)),
            ct
        );

        Assert.Equal(expected, results.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, sessions.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, issue.StatusCode);
    }
}
