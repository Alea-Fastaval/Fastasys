using System.Net;
using System.Net.Http.Json;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Signup.Forms;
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
        using var signupManager = await helper.CreateClientWithPrivilegeAsync("signup_form_edit");
        int activityId, scenarioId, morningId, afternoonId;
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            if (!await db.SignupConfigModules.AnyAsync(module => module.Key == "activities", ct))
                db.SignupConfigModules.Add(new SignupConfigModule { Key = "activities", Definition = "{\"day_cutoff\":4}" });
            var activity = new Activity { Title = "Synthetic Junior", Type = ActivityType.Junior };
            var scenario = new Activity { Title = "Synthetic scenario", Type = ActivityType.Scenario };
            var start = new DateTime(2027, 3, 25, 8, 0, 0, DateTimeKind.Utc);
            var morning = new Schedule { Activity = activity, StartTime = start, EndTime = start.AddHours(2) };
            var afternoon = new Schedule { Activity = activity, StartTime = start.AddHours(4), EndTime = start.AddHours(6) };
            var outside = new Schedule { Activity = activity, StartTime = start.AddDays(5), EndTime = start.AddDays(5).AddHours(2) };
            db.AddRange(morning, afternoon, outside, scenario);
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
        Assert.Equal(HttpStatusCode.Forbidden, (await view.PutAsJsonAsync(path + "/automatic", new JuniorSignupModeDraft(true), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await junior.PutAsJsonAsync(path + "/automatic", new JuniorSignupModeDraft(true), ct)).StatusCode);
        var automatic = Assert.Single((await junior.GetFromJsonAsync<JuniorSignupDayDto[]>(path, ct))!);
        Assert.NotNull(automatic.GroupId);
        Assert.True(automatic.CapacityDerived);
        Assert.False(automatic.CanConfigure);
        Assert.Equal(0, automatic.MaxPlayerWishes);
        Assert.Equal(HttpStatusCode.Conflict, (await junior.PutAsJsonAsync(path + day, draft, ct)).StatusCode);
        const string configPath = "/api/management/signup-form/config/activities/value";
        var changedCutoff = await signupManager.PutAsJsonAsync(configPath, new { path = new[] { "day_cutoff" }, value = 5 }, ct);
        Assert.Equal(HttpStatusCode.Conflict, changedCutoff.StatusCode);
        Assert.Equal("junior_group_day_settings_in_use", (await changedCutoff.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(ct)).GetProperty("code").GetString());
        var narrowed = await signupManager.PutAsJsonAsync("/api/management/signup-settings/dates", new
        {
            revision = 0,
            signupStartLocal = (DateTime?)null,
            signupEnd = (DateOnly?)null,
            juniorSignupStartLocal = (DateTime?)null,
            conventionStart = new DateOnly(2027, 3, 26),
            conventionEnd = new DateOnly(2027, 3, 29),
            payByDay = (DateOnly?)null,
        }, ct);
        Assert.Equal(HttpStatusCode.Conflict, narrowed.StatusCode);
        Assert.Equal("junior_group_day_settings_in_use", (await narrowed.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(ct)).GetProperty("code").GetString());
        var expanded = await signupManager.PutAsJsonAsync("/api/management/signup-settings/dates", new
        {
            revision = 0,
            signupStartLocal = (DateTime?)null,
            signupEnd = (DateOnly?)null,
            juniorSignupStartLocal = (DateTime?)null,
            conventionStart = new DateOnly(2027, 3, 24),
            conventionEnd = new DateOnly(2027, 3, 30),
            payByDay = (DateOnly?)null,
        }, ct);
        Assert.Equal(HttpStatusCode.Conflict, expanded.StatusCode);
        Assert.Equal("junior_group_day_settings_in_use", (await expanded.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(ct)).GetProperty("code").GetString());
        // A settings writer's lease must prevent an occurrence update from reading day configuration
        // and taking physical schedule locks until the settings decision is complete.
        using (var scope = host.Services.CreateScope())
        {
            var guard = scope.ServiceProvider.GetRequiredService<IJuniorSignupSettingsGuard>();
            var lease = await guard.AcquireWriteLeaseAsync(ct);
            Assert.NotNull(lease);
            var update = junior.PutAsJsonAsync($"/api/activities/{activityId}/schedules/{morningId}", new
            {
                startTime = new DateTimeOffset(2027, 3, 25, 8, 0, 0, TimeSpan.Zero),
                endTime = new DateTimeOffset(2027, 3, 25, 10, 0, 0, TimeSpan.Zero),
                roomId = (int?)null,
            }, ct);
            try
            {
                Assert.NotSame(update, await Task.WhenAny(update, Task.Delay(150, ct)));
            }
            finally
            {
                await lease!.DisposeAsync();
            }
            Assert.Equal(HttpStatusCode.OK, (await update.WaitAsync(TimeSpan.FromSeconds(10), ct)).StatusCode);
        }
        var unchanged = Assert.Single((await junior.GetFromJsonAsync<JuniorSignupDayDto[]>(path, ct))!);
        Assert.Equal(automatic.GroupId, unchanged.GroupId);
        Assert.Equal(HttpStatusCode.NoContent, (await junior.PutAsJsonAsync(path + "/automatic", new JuniorSignupModeDraft(false), ct)).StatusCode);
    }
}
