using System.Net;
using System.Net.Http.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Activities.Runs;
using Fastasys.Tests.testHelpers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Tests;

public sealed class JuniorParticipantSheetHttpTests(PostgresHttpFixture fixture) : IClassFixture<PostgresHttpFixture>
{
    [PostgresFact]
    public async Task SharedJuniorWishProducesOnlyEachParticipantsActualTeamOnStaffSheet()
    {
        var ct = TestContext.Current.CancellationToken;
        using var host = fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Convention:Start", "2027-03-24");
            builder.UseSetting("Convention:End", "2027-03-29");
        });
        var helper = new TestHelper(host);
        using var staff = await helper.CreateClientWithPrivilegeAsync(["activity_edit", "team_assignment_edit", "participant_edit"]);
        var startsAt = new DateTime(2027, 3, 27, 8, 0, 0, DateTimeKind.Utc);
        var afternoonStartsAt = startsAt.AddHours(4);
        const string title = "Synthetic Junior shared game";
        var participants = new[] { "Morning", "Afternoon", "Unassigned" }
            .Select(name => new Participant { FirstName = name, LastName = "Synthetic", CategoryId = ParticipantCategory.JuniorId })
            .ToArray();
        int activityId, morningRunId, afternoonRunId, morningId, afternoonId;
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var activity = new Activity { Title = title, Type = ActivityType.Junior, MinPlayersPerTeam = 1, MaxPlayersPerTeam = 3 };
            var morning = new Schedule { Activity = activity, StartTime = startsAt, EndTime = startsAt.AddHours(2) };
            var afternoon = new Schedule { Activity = activity, StartTime = afternoonStartsAt, EndTime = afternoonStartsAt.AddHours(2) };
            var morningRun = new Run { Schedule = morning, Room = new Room { Name = "Synthetic AM room" }, Number = 1 };
            var afternoonRun = new Run { Schedule = afternoon, Room = new Room { Name = "Synthetic PM room" }, Number = 1 };
            db.AddRange(morningRun, afternoonRun);
            db.SignupSubmissions.AddRange(participants.Select(person => new SignupSubmission
            {
                Participant = person,
                Token = Guid.NewGuid().ToString("N"),
                ConfirmedAt = startsAt.AddMonths(-1)
            }));
            await db.SaveChangesAsync(ct);
            (activityId, morningRunId, afternoonRunId, morningId, afternoonId) = (activity.Id, morningRun.Id, afternoonRun.Id, morning.Id, afternoon.Id);
        }

        var path = $"/api/activities/{activityId}/junior-signup-groups";
        Assert.Equal(HttpStatusCode.NoContent, (await staff.PutAsJsonAsync(path + "/automatic", new JuniorSignupModeDraft(true), ct)).StatusCode);
        var group = Assert.Single((await staff.GetFromJsonAsync<JuniorSignupDayDto[]>(path, ct))!);
        var groupId = Assert.IsType<int>(group.GroupId);
        Assert.Equal(new[] { morningId, afternoonId }.Order(), group.ScheduleIds);
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            db.JuniorSignupGroupWishes.AddRange(participants.Select(person => new JuniorSignupGroupWish
            {
                GroupId = groupId,
                ParticipantId = person.Id,
                Role = RunSeatRole.Player,
                Priority = 1
            }));
            await db.SaveChangesAsync(ct);
        }

        Assert.Equal(HttpStatusCode.OK, (await staff.PostAsJsonAsync($"/api/runs/{morningRunId}/seats", new CreateRunSeatDto(participants[0].Id, RunSeatRole.Player), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await staff.PostAsJsonAsync($"/api/runs/{afternoonRunId}/seats", new CreateRunSeatDto(participants[1].Id, RunSeatRole.Player), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await staff.PostAsJsonAsync($"/api/runs/{afternoonRunId}/seats", new CreateRunSeatDto(participants[0].Id, RunSeatRole.Player), ct)).StatusCode);

        async Task<ParticipantSheetDto> SheetAsync(Participant person) =>
            Assert.IsType<ParticipantSheetDto>(await staff.GetFromJsonAsync<ParticipantSheetDto>($"/api/participants/{person.Id}/sheet", ct));

        var morningEntry = Assert.Single((await SheetAsync(participants[0])).Activities);
        Assert.Equal((title, startsAt, startsAt.AddHours(2), "Synthetic AM room"), (morningEntry.Title, morningEntry.StartsAt, morningEntry.EndsAt, morningEntry.RunRoom));
        var afternoonEntry = Assert.Single((await SheetAsync(participants[1])).Activities);
        Assert.Equal((title, afternoonStartsAt, afternoonStartsAt.AddHours(2), "Synthetic PM room"), (afternoonEntry.Title, afternoonEntry.StartsAt, afternoonEntry.EndsAt, afternoonEntry.RunRoom));
        Assert.Empty((await SheetAsync(participants[2])).Activities);

        Assert.Equal(HttpStatusCode.OK, (await staff.DeleteAsync($"/api/runs/{morningRunId}/seats/{participants[0].Id}", ct)).StatusCode);
        Assert.Empty((await SheetAsync(participants[0])).Activities);
        Assert.Equal(afternoonEntry, Assert.Single((await SheetAsync(participants[1])).Activities));
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            Assert.Equal(participants.Select(person => person.Id).Order(),
                await db.JuniorSignupGroupWishes.Where(wish => wish.GroupId == groupId).OrderBy(wish => wish.ParticipantId).Select(wish => wish.ParticipantId).ToArrayAsync(ct));
            Assert.Equal(2, await db.Schedules.CountAsync(schedule => schedule.ActivityId == activityId, ct));
        }
    }
}
