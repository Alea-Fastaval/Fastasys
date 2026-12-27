using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Lodging.Groups;
using Fastasys.ApiService.Modules.Lodging.Assignments;
using Fastasys.ApiService.Modules.Lodging.Planning;
using Fastasys.ApiService.Modules.Lodging.Contracts;
using System.Security.Claims;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Services;
using Fastasys.Tests.testHelpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.Tests;

public sealed class LodgingPostgresTests
{
    [PostgresFact]
    public async Task ConcurrentPlannerRequestsCannotOverbookFinalBed()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        var night = new DateOnly(2027, 3, 24);
        var convention = Options.Create(new ConventionOptions { Start = night, End = night.AddDays(1) });
        var room = new Room { Name = "Hall", AllowsSleeping = true, SleepingCapacity = 1, LodgingRoomType = "regular" };
        var first = new Participant { FirstName = "First", BirthDate = new DateOnly(1990, 1, 1), SleepingAreas = [SleepingArea.Regular] };
        var second = new Participant { FirstName = "Second", BirthDate = new DateOnly(1990, 1, 1), SleepingAreas = [SleepingArea.Regular] };

        await using (var setup = new FastasysDbContext(database.Options))
        {
            await setup.Database.MigrateAsync(ct);
            Assert.False(setup.Database.HasPendingModelChanges());
            Assert.Equal(2, await setup.Privileges.CountAsync(item => item.Key == "lodging_edit" || item.Key == "lodging_view", ct));
            var ticket = new TicketType { Kind = TicketKind.Sleeping, Day = night, Name = "Wednesday night" };
            setup.AddRange(room, first, second, ticket);
            setup.ParticipantTickets.AddRange(
                new ParticipantTicket { Participant = first, TicketType = ticket },
                new ParticipantTicket { Participant = second, TicketType = ticket });
            await setup.SaveChangesAsync(ct);
        }

        await using var db1 = new FastasysDbContext(database.Options);
        await using var db2 = new FastasysDbContext(database.Options);
        LodgingController Planner(FastasysDbContext db) => new(ParticipantModuleTestServices.Resolve<LodgingQueries>(db, convention), ParticipantModuleTestServices.Resolve<SaveLodgingAssignments>(db, convention), ParticipantModuleTestServices.Resolve<ApplyDefaultLodging>(db, convention), ParticipantModuleTestServices.Resolve<ChangeLodgingGroup>(db, convention))
        {
            ControllerContext = new()
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("privilege", "lodging_edit")], "test")),
                },
            },
        };
        var placements = await Task.WhenAll(
            Planner(db1).UpdateAssignments(new([new(first.Id, night, room.Id, "assigned")]), ct),
            Planner(db2).UpdateAssignments(new([new(second.Id, night, room.Id, "assigned")]), ct));
        Assert.Single(placements, placement => placement.Value is LodgingSnapshot);
        Assert.Single(placements, placement => placement.Result is ConflictObjectResult);
        await using var verify = new FastasysDbContext(database.Options);
        Assert.Equal(1, await verify.LodgingAssignments.CountAsync(ct));
    }
}
