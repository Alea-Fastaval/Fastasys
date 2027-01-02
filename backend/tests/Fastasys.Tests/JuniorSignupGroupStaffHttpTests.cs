using System.Net;
using System.Net.Http.Json;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.Tests.testHelpers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Tests;

public sealed class JuniorSignupGroupStaffHttpTests(PostgresHttpFixture fixture) : IClassFixture<PostgresHttpFixture>
{
    [PostgresFact]
    public async Task ScopedManagerCanConfigureAllJuniorOccurrencesButNotOtherActivityTypes()
    {
        var ct = TestContext.Current.CancellationToken;
        using var host = fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Convention:Start", "2027-03-24");
            builder.UseSetting("Convention:End", "2027-03-29");
        });
        var helper = new TestHelper(host);
        using var junior = await helper.CreateClientWithPrivilegeAsync("activity_junior_manage");
        using var view = await helper.CreateClientWithPrivilegeAsync("activity_junior_view");
        using var other = await helper.CreateClientWithPrivilegeAsync("activity_scenario_manage");
        int activityId, scenarioId, morningId, afternoonId;
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var activity = new Activity { Title = "Synthetic Junior", Type = ActivityType.Junior };
            var scenario = new Activity { Title = "Synthetic scenario", Type = ActivityType.Scenario };
            var start = new DateTime(2027, 3, 25, 8, 0, 0, DateTimeKind.Utc);
            var morning = new Schedule { Activity = activity, StartTime = start, EndTime = start.AddHours(2) };
            var afternoon = new Schedule { Activity = activity, StartTime = start.AddHours(4), EndTime = start.AddHours(6) };
            db.AddRange(morning, afternoon, scenario);
            await db.SaveChangesAsync(ct);
            (activityId, scenarioId, morningId, afternoonId) = (activity.Id, scenario.Id, morning.Id, afternoon.Id);
        }

        var path = $"/api/activities/{activityId}/junior-signup-groups";
        const string day = "/2027-03-25";
        var draft = new JuniorSignupDayDraft([morningId, afternoonId], 15);
        Assert.Equal(HttpStatusCode.Forbidden, (await view.PutAsJsonAsync(path + day, draft, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(path, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await junior.GetAsync($"/api/activities/{scenarioId}/junior-signup-groups", ct)).StatusCode);
        var before = Assert.Single((await junior.GetFromJsonAsync<JuniorSignupDayDto[]>(path, ct))!);
        Assert.Null(before.GroupId);
        Assert.True(before.CanConfigure);
        Assert.Equal(HttpStatusCode.NoContent, (await junior.PutAsJsonAsync(path + day, draft, ct)).StatusCode);
        var grouped = Assert.Single((await junior.GetFromJsonAsync<JuniorSignupDayDto[]>(path, ct))!);
        Assert.NotNull(grouped.GroupId);
        Assert.Equal(15, grouped.MaxPlayerWishes);
        Assert.Equal(new[] { morningId, afternoonId }.Order(), grouped.ScheduleIds);
        Assert.Equal(HttpStatusCode.NoContent, (await junior.DeleteAsync(path + day, ct)).StatusCode);
        Assert.Null(Assert.Single((await junior.GetFromJsonAsync<JuniorSignupDayDto[]>(path, ct))!).GroupId);
    }
}
