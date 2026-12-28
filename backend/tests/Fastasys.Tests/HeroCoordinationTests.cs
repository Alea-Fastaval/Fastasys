using Fastasys.ApiService.Modules.HeroForce.Shifts;
using Fastasys.ApiService.Workflows.Programme;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.HeroForce.Coordination;
using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Fastasys.ApiService.Modules.HeroForce.Availability;
using HeroDbContext = Fastasys.Modules.HeroForce.Persistence.HeroDbContext;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using System.Net.Http.Json;
using System.Text.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules;
using Fastasys.ApiService.Modules.HeroForce.AssignParticipant;
using Fastasys.Tests.testHelpers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace Fastasys.Tests;

public class HeroCoordinationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset Start = new(2027, 3, 25, 9, 0, 0, TimeSpan.Zero);

    private static ServiceProvider AssignmentServices(FastasysDbContext db, params IInterceptor[] interceptors)
    {
        var services = new ServiceCollection()
            .AddSingleton(db)
            .AddSingleton(TimeProvider.System)
            .AddSingleton(Microsoft.Extensions.Options.Options.Create(new Fastasys.ApiService.Services.ConventionOptions { Start = new(2027, 3, 24), End = new(2027, 3, 29) }))
            .AddFastasysModules()
            .AddScoped<HeroDbContext>(_ => new HeroDbContext(new DbContextOptionsBuilder<HeroDbContext>()
                .UseNpgsql(db.Database.GetConnectionString()).AddInterceptors(interceptors).Options));
        foreach (var interceptor in interceptors) services.AddSingleton<IInterceptor>(interceptor);
        return services.BuildServiceProvider();
    }

    private static HeroCoordinationController Controller(FastasysDbContext db, IServiceProvider services) =>
        new(db, services.GetRequiredService<AssignParticipant>(), services.GetRequiredService<UpdateHeroShift>(), services.GetRequiredService<IOrganizerAreaFacts>(), services.GetRequiredService<HeroShiftAttendance>(), services.GetRequiredService<Fastasys.ApiService.Modules.Participants.Contracts.IParticipantEligibility>(), services.GetRequiredService<IHeroAvailabilityEditor>(), services.GetRequiredService<IHeroShiftOperations>());

    [PostgresFact]
    public async Task RealSignupCategoryAndShiftAreLinkedWithoutRewritingLegacyRows()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        db.HeroForceCategories.Add(new HeroForceCategory { Name = "Legacy" });
        await db.SaveChangesAsync(Ct);
        using var services = AssignmentServices(db);
        var controller = Controller(db, services);

        Assert.IsType<NoContentResult>(await controller.CreateCategory(new("  Kaffe  ", "Coffee"), Ct));
        var category = await db.HeroTaskCategories.SingleAsync(c => c.NameDanish == "Kaffe", Ct);
        Assert.IsType<ConflictObjectResult>(await controller.CreateCategory(new("kaffe", null), Ct));
        Assert.IsType<NoContentResult>(
            await controller.CreateShift(new(category.Id, "Brew", Start, Start.AddHours(2), 2), Ct)
        );
        Assert.IsType<NoContentResult>(
            await controller.CreateShift(new(category.Id, "Clean", Start.AddHours(2), Start.AddHours(4), 1), Ct)
        );
        Assert.Equal(1, await db.HeroForceCategories.CountAsync(c => c.AvailabilityCategoryId == category.Id, Ct));
        Assert.Null((await db.HeroForceCategories.SingleAsync(c => c.Name == "Legacy", Ct)).AvailabilityCategoryId);

        var volunteer = new Participant
        {
            FirstName = "Test",
            Nickname = "Volunteer",
            Email = "hidden@invalid.example",
        };
        db.ParticipantHeroAvailability.Add(
            new ParticipantHeroAvailability
            {
                Participant = volunteer,
                Category = category,
                Date = DateOnly.FromDateTime(Start.UtcDateTime),
                Period = HeroPeriod.Morning,
            }
        );
        await db.SaveChangesAsync(Ct);
        var result = Assert.IsType<OkObjectResult>(await controller.Overview(Ct));
        var json = JsonSerializer.SerializeToElement(result.Value);
        Assert.Equal("Volunteer", json.GetProperty("Availability")[0].GetProperty("Name").GetString());
        Assert.DoesNotContain("hidden@", json.ToString());
        Assert.Equal(category.Id, json.GetProperty("Shifts")[0].GetProperty("AvailabilityCategoryId").GetInt32());
    }

    [PostgresFact]
    public async Task StaffingRejectsOverlapsAndOverfillingButAllowsBackToBackTasks()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var (first, overlap, next, volunteer, other) = await SeedShifts(db);
        using var services = AssignmentServices(db);
        var controller = Controller(db, services);
        Assert.IsType<NoContentResult>(await controller.Assign(first.Id, new(volunteer.Id), Ct));
        Assert.IsType<NoContentResult>(await controller.Assign(first.Id, new(volunteer.Id), Ct));
        Assert.IsType<ConflictObjectResult>(await controller.Assign(first.Id, new(other.Id), Ct));
        Assert.IsType<ConflictObjectResult>(await controller.Assign(overlap.Id, new(volunteer.Id), Ct));
        Assert.IsType<NoContentResult>(await controller.Assign(next.Id, new(volunteer.Id), Ct));
        Assert.IsType<NoContentResult>(await controller.Unassign(first.Id, volunteer.Id, Ct));
        Assert.IsType<NoContentResult>(await controller.Assign(first.Id, new(other.Id), Ct));
    }

    [PostgresTheory]
    [InlineData(PostgresErrorCodes.SerializationFailure, true)]
    [InlineData(PostgresErrorCodes.ForeignKeyViolation, false)]
    public async Task AssignmentOnlyTranslatesExpectedWrappedDatabaseConflicts(string sqlState, bool expectedConflict)
    {
        var failure = new AssignmentSaveFailure(sqlState);
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var (shift, _, _, volunteer, _) = await SeedShifts(db);
        using var services = AssignmentServices(db, failure);
        var controller = Controller(db, services);

        failure.Armed = true;
        if (expectedConflict)
        {
            var result = Assert.IsType<ConflictObjectResult>(await controller.Assign(shift.Id, new(volunteer.Id), Ct));
            Assert.Equal("retry", JsonSerializer.SerializeToElement(result.Value).GetProperty("code").GetString());
        }
        else
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                controller.Assign(shift.Id, new(volunteer.Id), Ct)
            );
        }
    }

    private sealed class AssignmentSaveFailure(string sqlState) : SaveChangesInterceptor
    {
        public bool Armed { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed)
                throw new InvalidOperationException(
                    "Provider execution strategy",
                    new DbUpdateException(
                        "Failed to write assignment",
                        new PostgresException("Test failure", "ERROR", "ERROR", sqlState)
                    )
                );
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    [PostgresFact]
    public async Task ParallelAssignmentsCannotBothTakeTheLastPlace()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var (first, _, _, volunteer, other) = await SeedShifts(db);
        await using var a = new FastasysDbContext(database.Options);
        await using var b = new FastasysDbContext(database.Options);
        using var servicesA = AssignmentServices(a);
        using var servicesB = AssignmentServices(b);
        var outcome = await Task.WhenAll(
            Controller(a, servicesA).Assign(first.Id, new(volunteer.Id), Ct),
            Controller(b, servicesB).Assign(first.Id, new(other.Id), Ct)
        );
        Assert.Single(outcome.OfType<NoContentResult>());
        Assert.Single(outcome.OfType<ConflictObjectResult>());
        Assert.Equal(1, await db.HeroForceShiftParticipants.CountAsync(row => row.ShiftId == first.Id, Ct));
    }

    [PostgresFact]
    public async Task AssignmentUsesAllActiveActivityBlocksAndKeepsExistingRowsOnRejection()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var (shift, _, _, volunteer, other) = await SeedShifts(db);
        var room = new Room { Name = "Reference slice room" };
        var designer = new Participant { FirstName = "Designer", OrganizerAreaId = OrganizerAreaIds.BoardGameDesignerId };
        db.Participants.Add(designer);
        db.ParticipantTickets.Add(new ParticipantTicket { Participant = designer, TicketType = db.TicketTypes.Single(row => row.Name == "Synthetic entrance") });

        Schedule MakeSchedule(string title, DateTime start, DateTime end, bool exclusive = true) => new()
        {
            Activity = new Activity { Title = title, IsTimeExclusive = exclusive, Type = exclusive ? ActivityType.Scenario : ActivityType.Quest },
            StartTime = start,
            EndTime = end,
        };

        RunSeat Seat(Schedule schedule, Participant participant) => new()
        {
            Run = new Run { Room = room, Number = 1, Schedule = schedule },
            Participant = participant,
            SeatNumber = 1,
        };

        var active = MakeSchedule("Active exclusive", shift.StartTime, shift.EndTime);
        var cancelled = MakeSchedule("Cancelled", shift.StartTime, shift.EndTime);
        cancelled.CancelledAt = Start;
        var nonExclusive = MakeSchedule("Nonexclusive", shift.StartTime, shift.EndTime, exclusive: false);
        var adjacent = MakeSchedule("Adjacent primary", shift.StartTime.AddHours(-2), shift.StartTime);
        // The extra block is an actual assigned play period, even when the primary interval ends before the shift.
        adjacent.AdditionalBlocks.Add(new ScheduleBlock
        {
            StartTime = shift.StartTime,
            EndTime = shift.EndTime,
        });
        var automatic = MakeSchedule("Automatic designer duty", shift.StartTime, shift.EndTime);
        automatic.Activity.AutoSignupCategory = AutoSignupCategory.Designer;
        db.AddRange(Seat(active, volunteer), Seat(cancelled, other), Seat(nonExclusive, other),
            Seat(adjacent, other), automatic);
        await db.SaveChangesAsync(Ct);

        using var services = AssignmentServices(db);
        var controller = Controller(db, services);
        var activeConflict = Assert.IsType<ConflictObjectResult>(await controller.Assign(shift.Id, new(volunteer.Id), Ct));
        var designerConflict = Assert.IsType<ConflictObjectResult>(await controller.Assign(shift.Id, new(designer.Id), Ct));
        Assert.Equal("overlap", JsonSerializer.SerializeToElement(activeConflict.Value).GetProperty("code").GetString());
        Assert.Equal("overlap", JsonSerializer.SerializeToElement(designerConflict.Value).GetProperty("code").GetString());
        Assert.Empty(await db.HeroForceShiftParticipants.AsNoTracking().ToListAsync(Ct));

        Assert.IsType<ConflictObjectResult>(await controller.Assign(shift.Id, new(other.Id), Ct));
        // Removing the extra block leaves only adjacent, cancelled and nonexclusive periods, which do not block.
        db.ScheduleBlocks.RemoveRange(adjacent.AdditionalBlocks);
        await db.SaveChangesAsync(Ct);
        Assert.IsType<NoContentResult>(await controller.Assign(shift.Id, new(other.Id), Ct));
        Assert.IsType<NoContentResult>(await controller.Assign(shift.Id, new(other.Id), Ct));
        var full = Assert.IsType<ConflictObjectResult>(await controller.Assign(shift.Id, new(volunteer.Id), Ct));
        Assert.Equal("full", JsonSerializer.SerializeToElement(full.Value).GetProperty("code").GetString());
        var assignment = Assert.Single(await db.HeroForceShiftParticipants.AsNoTracking().ToListAsync(Ct));
        Assert.Equal(other.Id, assignment.ParticipantId);
        Assert.Equal(shift.Id, assignment.ShiftId);
        Assert.Equal(4, await db.RunSeats.CountAsync(Ct));
    }

    [PostgresFact]
    public async Task EditingShiftPreservesAssignmentsAndRejectsCapacityOverlapAndStaleChanges()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var seed = new FastasysDbContext(database.Options);
        var (first, _, next, volunteer, other) = await SeedShifts(seed);
        first.MaxParticipants = 2;
        await seed.SaveChangesAsync(Ct);
        using (var services = AssignmentServices(seed))
        {
            var controller = Controller(seed, services);
            Assert.IsType<NoContentResult>(await controller.Assign(first.Id, new(volunteer.Id), Ct));
            Assert.IsType<NoContentResult>(await controller.Assign(first.Id, new(other.Id), Ct));
            Assert.IsType<NoContentResult>(await controller.Assign(next.Id, new(volunteer.Id), Ct));
        }
        var original = new HeroShiftValues(null, first.Title, Start, Start.AddHours(2), 2);
        var taskCategory = new HeroTaskCategory { NameDanish = "Ny kategori", NameEnglish = "New category" };
        seed.HeroTaskCategories.Add(taskCategory);
        var activity = new Activity { Title = "Busy", IsTimeExclusive = true };
        var schedule = new Schedule { Activity = activity, StartTime = Start.AddHours(-2).UtcDateTime, EndTime = Start.UtcDateTime };
        seed.Add(new RunSeat { Participant = other, Run = new Run { Room = new Room { Name = "Synthetic" }, Schedule = schedule, Number = 1 }, SeatNumber = 1 });
        await seed.SaveChangesAsync(Ct);

        async Task<ShiftUpdateOutcome> Edit(HeroShiftValues expected, HeroShiftValues change)
        {
            await using var db = new FastasysDbContext(database.Options);
            using var services = AssignmentServices(db);
            return await services.GetRequiredService<UpdateHeroShift>().ExecuteAsync(first.Id, new(expected, change), Ct);
        }

        Assert.Equal(ShiftUpdateOutcome.Full, await Edit(original, original with { Capacity = 1 }));
        Assert.Equal(ShiftUpdateOutcome.Overlap, await Edit(original, original with { End = Start.AddHours(3) }));
        Assert.Equal(ShiftUpdateOutcome.Overlap, await Edit(original, original with { Start = Start.AddHours(-1) }));
        var revised = original with { Title = "Updated task", Capacity = 3, Start = Start.AddMinutes(15), End = Start.AddHours(1), CategoryId = taskCategory.Id };
        Assert.Equal(ShiftUpdateOutcome.Updated, await Edit(original, revised));
        Assert.Equal(ShiftUpdateOutcome.Retry, await Edit(original, original with { Title = "Stale edit" }));

        await using var verify = new FastasysDbContext(database.Options);
        var saved = await verify.HeroForceShifts.AsNoTracking().Include(s => s.Category).SingleAsync(s => s.Id == first.Id, Ct);
        Assert.Equal(taskCategory.Id, saved.Category.AvailabilityCategoryId);
        Assert.Equal(revised.Title, saved.Title);
        Assert.Equal(revised.End.UtcDateTime, saved.EndTime);
        Assert.Equal(3, saved.MaxParticipants);
        Assert.Equal(new[] { volunteer.Id, other.Id }.Order(), (await verify.HeroForceShiftParticipants.Where(a => a.ShiftId == first.Id)
            .Select(a => a.ParticipantId).ToArrayAsync(Ct)).Order());
    }

    [PostgresFact]
    public async Task ConcurrentCapacityReductionAndAssignmentCannotOverfillShift()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var seed = new FastasysDbContext(database.Options);
        var (first, _, _, volunteer, other) = await SeedShifts(seed);
        first.MaxParticipants = 2;
        await seed.SaveChangesAsync(Ct);
        using (var services = AssignmentServices(seed))
            Assert.IsType<NoContentResult>(await Controller(seed, services).Assign(first.Id, new(volunteer.Id), Ct));

        await using var a = new FastasysDbContext(database.Options);
        await using var b = new FastasysDbContext(database.Options);
        using var servicesA = AssignmentServices(a);
        using var servicesB = AssignmentServices(b);
        var expected = new HeroShiftValues(null, first.Title, Start, Start.AddHours(2), 2);
        var edit = servicesA.GetRequiredService<UpdateHeroShift>().ExecuteAsync(first.Id, new(expected, expected with { Capacity = 1 }), Ct);
        var assignment = servicesB.GetRequiredService<AssignParticipant>().ExecuteAsync(first.Id, other.Id, Ct);
        await Task.WhenAll(edit, assignment);
        Assert.True((edit.Result == ShiftUpdateOutcome.Updated) != (assignment.Result == AssignmentOutcome.Assigned));
        await using var verify = new FastasysDbContext(database.Options);
        var shift = await verify.HeroForceShifts.AsNoTracking().SingleAsync(s => s.Id == first.Id, Ct);
        Assert.Equal(shift.MaxParticipants, await verify.HeroForceShiftParticipants.CountAsync(a => a.ShiftId == first.Id, Ct));
    }

    [PostgresFact]
    public async Task AssignmentRouteUsesRegisteredModuleServicesAndExistingAuthorization()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var factory = new PostgresWebApplicationFactory(database.ConnectionString);
        int shiftId;
        int participantId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var (shift, _, _, participant, _) = await SeedShifts(db);
            shiftId = shift.Id;
            participantId = participant.Id;
        }

        var path = $"/api/hero-force/coordination/shifts/{shiftId}/assignments";
        var request = new AssignHeroParticipant(participantId);
        using var anonymous = factory.CreateClient();
        using var viewer = await new TestHelper(factory).CreateClientWithPrivilegeAsync("hero_force_view");
        using var coordinator = await new TestHelper(factory).CreateClientWithPrivilegeAsync("hero_force_management");

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync(path, request, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsJsonAsync(path, request, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await coordinator.PutAsJsonAsync(path, request, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await coordinator.PutAsJsonAsync(path, request, Ct)).StatusCode);
        var shiftPath = $"/api/hero-force/coordination/shifts/{shiftId}";
        var expected = new HeroShiftValues(null, "First", Start, Start.AddHours(2), 1);
        var update = new UpdateHeroShiftRequest(expected, expected with { Title = "Renamed" });
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync(shiftPath, update, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsJsonAsync(shiftPath, update, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await coordinator.PutAsJsonAsync(shiftPath, update, Ct)).StatusCode);

        using var read = factory.Services.CreateScope();
        var stored = read.ServiceProvider.GetRequiredService<FastasysDbContext>();
        var assignment = Assert.Single(await stored.HeroForceShiftParticipants.AsNoTracking()
            .Where(a => a.ShiftId == shiftId).ToListAsync(Ct));
        Assert.Equal(participantId, assignment.ParticipantId);
    }

    [PostgresFact]
    public async Task StaffingRequestsUseManagerRouteAndKeepRequestedAndPlannedNumbersIndependent()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var factory = new PostgresWebApplicationFactory(database.ConnectionString);
        int areaId, categoryId, sundayId, saturdayId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var area = new OrganizerArea { NameDanish = "Synthetic area" };
            var category = new HeroTaskCategory { NameDanish = "Synthetic category", NameEnglish = "Synthetic category" };
            db.AddRange(area, category);
            var sunday = new Participant { FirstName = "Sunday" };
            var saturday = new Participant { FirstName = "Saturday" };
            db.AddRange(new ParticipantTicket { Participant = sunday, TicketType = new() { Name = "Sunday entrance", Kind = TicketKind.Entrance, Day = new(2027, 3, 28) } },
                new ParticipantTicket { Participant = saturday, TicketType = new() { Name = "Saturday entrance", Kind = TicketKind.Entrance, Day = new(2027, 3, 27) } },
                new ParticipantTicket { Participant = saturday, TicketType = new() { Name = "Sunday sleeping", Kind = TicketKind.Sleeping, Day = new(2027, 3, 28) } });
            await db.SaveChangesAsync(Ct);
            areaId = area.Id; categoryId = category.Id; sundayId = sunday.Id; saturdayId = saturday.Id;
        }
        var start = new DateTimeOffset(2027, 3, 28, 13, 0, 0, TimeSpan.Zero);
        var input = new StaffingRequestInput(areaId, "Ottofest", "Decorate the hall", "Entrance A", start, start.AddHours(3), 5);
        var path = "/api/hero-force/coordination/requests";
        using var anonymous = factory.CreateClient();
        using var viewer = await new TestHelper(factory).CreateClientWithPrivilegeAsync("hero_force_view");
        using var manager = await new TestHelper(factory).CreateClientWithPrivilegeAsync("hero_force_management");
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync(path, input, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync(path, input, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostAsJsonAsync(path, input with { End = input.End.AddMinutes(1) }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await manager.PostAsJsonAsync(path, input, Ct)).StatusCode);

        int requestId, revision;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var row = await db.HeroStaffingRequests.SingleAsync(Ct);
            requestId = row.Id; revision = row.Revision;
            Assert.Empty(await db.HeroForceShifts.ToArrayAsync(Ct));
        }
        Assert.Equal(HttpStatusCode.NoContent, (await manager.PostAsJsonAsync(path + $"/{requestId}/shifts", new PlanStaffingRequest(categoryId, 4, revision), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await manager.DeleteAsync(path + $"/{requestId}?revision={revision}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await manager.PutAsJsonAsync(path + $"/{requestId}", input with { RequestedParticipants = 6, Revision = revision }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PutAsJsonAsync(path + $"/{requestId}", input with { Revision = revision }, Ct)).StatusCode);

        int shiftId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var request = await db.HeroStaffingRequests.SingleAsync(Ct);
            var shift = await db.HeroForceShifts.SingleAsync(Ct);
            Assert.Equal(6, request.RequestedParticipants);
            Assert.Equal(4, shift.MaxParticipants);
            Assert.Equal("Entrance A", shift.MeetingPlace);
            Assert.Equal("Decorate the hall", shift.Description);
            Assert.True(shift.UsesTaskStart);
            Assert.Empty(await db.HeroForceShiftParticipants.ToArrayAsync(Ct));
            shiftId = shift.Id;
        }
        var overview = await manager.GetFromJsonAsync<JsonElement>("/api/hero-force/coordination", Ct);
        Assert.Equal(start.AddMinutes(-15), Assert.Single(overview.GetProperty("requests").EnumerateArray()).GetProperty("arrival").GetDateTimeOffset());
        Assert.Equal(start.AddMinutes(-15), Assert.Single(overview.GetProperty("shifts").EnumerateArray()).GetProperty("arrivalTime").GetDateTimeOffset());
        var shiftPath = $"/api/hero-force/coordination/shifts/{shiftId}";
        var candidates = await manager.GetFromJsonAsync<JsonElement>(shiftPath + "/candidates", Ct);
        Assert.Equal(sundayId, Assert.Single(candidates.EnumerateArray()).GetProperty("participantId").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PutAsJsonAsync(shiftPath + "/assignments", new AssignHeroParticipant(saturdayId), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await manager.PutAsJsonAsync(shiftPath + "/assignments", new AssignHeroParticipant(sundayId), Ct)).StatusCode);
        using var verify = factory.Services.CreateScope();
        Assert.Equal(sundayId, (await verify.ServiceProvider.GetRequiredService<FastasysDbContext>().HeroForceShiftParticipants.SingleAsync(Ct)).ParticipantId);
    }

    [PostgresFact]
    public async Task ProgrammeLockPreventsConcurrentHeroAndGameAssignmentsAndBlocksMoveAndRestore()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var (shift, _, _, volunteer, other) = await SeedShifts(db);
        shift.StartTime = Start.AddHours(3).UtcDateTime;
        shift.EndTime = Start.AddHours(6).UtcDateTime;
        shift.UsesTaskStart = true;
        shift.MeetingPlace = "Hall A";
        shift.MaxParticipants = 2;
        var activity = new Activity { Title = "Two-block game", Type = ActivityType.BoardGame, MaxPlayersPerTeam = 5, IsTimeExclusive = false };
        var schedule = new Schedule { Activity = activity, StartTime = Start.UtcDateTime, EndTime = Start.AddHours(1).UtcDateTime };
        var block = new ScheduleBlock { StartTime = Start.AddHours(2).AddMinutes(50).UtcDateTime, EndTime = Start.AddHours(4).UtcDateTime };
        schedule.AdditionalBlocks.Add(block);
        var run = new Run { Schedule = schedule, Room = new Room { Name = "Game room" }, Number = 1 };
        db.Add(run);
        await db.SaveChangesAsync(Ct);

        using var services = AssignmentServices(db);
        var coordinator = Controller(db, services);
        // Actual game assignment in the extra block conflicts even though the game is not time-exclusive.
        db.RunSeats.Add(new RunSeat { Run = run, Participant = volunteer, SeatNumber = 1 });
        await db.SaveChangesAsync(Ct);
        Assert.IsType<ConflictObjectResult>(await coordinator.Assign(shift.Id, new(volunteer.Id), Ct));
        db.RunSeats.RemoveRange(await db.RunSeats.ToArrayAsync(Ct));
        await db.SaveChangesAsync(Ct);
        Assert.IsType<NoContentResult>(await coordinator.Assign(shift.Id, new(volunteer.Id), Ct));

        Fastasys.ApiService.Modules.Activities.Runs.RunsController Runs(FastasysDbContext context) => new(context,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Fastasys.ApiService.Modules.Activities.Runs.RunsController>.Instance,
            new Fastasys.ApiService.Modules.Activities.Karma.KarmaService(context), TestRoomFacts.Booking(context),
            ParticipantModuleTestServices.Resolve<ProgrammeConflicts>(context), new ActivityRunTestServices(context))
        { ControllerContext = TeamPlacementTestContext.Create() };
        var blocked = Assert.IsType<ConflictObjectResult>((await Runs(db).CreateSeat(run.Id, new(volunteer.Id, RunSeatRole.Player))).Result);
        Assert.Equal("hero_shift_overlap", JsonSerializer.SerializeToElement(blocked.Value).GetProperty("code").GetString());

        // Both actual write entry points wait on the same transaction lock before their conflict reads.
        await using var held = await Fastasys.ApiService.Modules.Activities.Schedules.ScheduleWriteLock.AcquireAsync(db, Array.Empty<int>(), lockProgramme: true);
        var heroAttempt = new ProgrammeLockAttempt();
        var gameAttempt = new ProgrammeLockAttempt();
        await using var a = new FastasysDbContext(new DbContextOptionsBuilder<FastasysDbContext>(database.Options).AddInterceptors(heroAttempt).Options);
        await using var b = new FastasysDbContext(new DbContextOptionsBuilder<FastasysDbContext>(database.Options).AddInterceptors(gameAttempt).Options);
        using var servicesA = AssignmentServices(a);
        var heroWrite = Controller(a, servicesA).Assign(shift.Id, new(other.Id), Ct);
        var gameWrite = Runs(b).CreateSeat(run.Id, new(other.Id, RunSeatRole.Player));
        await Task.WhenAll(heroAttempt.Started.Task, gameAttempt.Started.Task).WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.False(heroWrite.IsCompleted);
        Assert.False(gameWrite.IsCompleted);
        await held!.CommitAsync(Ct);
        await Task.WhenAll(heroWrite, gameWrite).WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.True((heroWrite.Result is NoContentResult) != (gameWrite.Result.Result is OkObjectResult));
        await using var verify = new FastasysDbContext(database.Options);
        Assert.True(await verify.HeroForceShiftParticipants.AnyAsync(row => row.ParticipantId == other.Id, Ct)
            != await verify.RunSeats.AnyAsync(row => row.ParticipantId == other.Id, Ct));

        // A retained assignment remains intact when moved or restored against the existing Hero Force task.
        var retained = new Schedule { ActivityId = activity.Id, StartTime = Start.AddHours(7).UtcDateTime, EndTime = Start.AddHours(8).UtcDateTime };
        verify.Add(new RunSeat { Run = new Run { Schedule = retained, Room = new Room { Name = "Retained" }, Number = 1 }, ParticipantId = volunteer.Id, SeatNumber = 1 });
        await verify.SaveChangesAsync(Ct);
        var replacement = new Fastasys.ApiService.Modules.Activities.Seats.ParticipantSeatsController(verify,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Fastasys.ApiService.Modules.Activities.Seats.ParticipantSeatsController>.Instance,
            ParticipantModuleTestServices.Resolve<ProgrammeConflicts>(verify), new ActivityRunTestServices(verify));
        Assert.IsType<ConflictObjectResult>((await replacement.Update(volunteer.Id, new([new(run.Id, RunSeatRole.Player)]))).Result);
        Assert.True(await verify.RunSeats.AnyAsync(row => row.Run.ScheduleId == retained.Id && row.ParticipantId == volunteer.Id, Ct));
        var activityController = new Fastasys.ApiService.Modules.Activities.Catalog.ActivitiesController(verify,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Fastasys.ApiService.Modules.Activities.Catalog.ActivitiesController>.Instance,
            new Fastasys.ApiService.Modules.Activities.Karma.KarmaService(verify), TestRoomFacts.Booking(verify),
            ParticipantModuleTestServices.Resolve<IActivityScheduleReferences>(verify), ParticipantModuleTestServices.Resolve<ProgrammeConflicts>(verify), ActivityModuleTestServices.Catalog(verify), ActivityModuleTestServices.Schedules(verify));
        var move = Assert.IsType<ConflictObjectResult>((await activityController.UpdateSchedule(activity.Id, retained.Id,
            new(Start.AddHours(3), Start.AddHours(4), null))).Result);
        Assert.Equal("hero_shift_overlap", JsonSerializer.SerializeToElement(move.Value).GetProperty("code").GetString());
        retained.CancelledAt = Start;
        retained.StartTime = Start.AddHours(3).UtcDateTime;
        retained.EndTime = Start.AddHours(4).UtcDateTime;
        await verify.SaveChangesAsync(Ct);
        var restore = Assert.IsType<ConflictObjectResult>((await activityController.SetCancellation(activity.Id, retained.Id, new(false))).Result);
        Assert.Equal("hero_shift_overlap", JsonSerializer.SerializeToElement(restore.Value).GetProperty("code").GetString());
        Assert.NotNull((await verify.Schedules.AsNoTracking().SingleAsync(row => row.Id == retained.Id, Ct)).CancelledAt);
        Assert.True(await verify.RunSeats.AnyAsync(row => row.Run.ScheduleId == retained.Id && row.ParticipantId == volunteer.Id, Ct));
        Assert.True(await verify.HeroForceShiftParticipants.AnyAsync(row => row.ParticipantId == volunteer.Id, Ct));
    }

    [PostgresFact]
    public async Task StaffingMigrationPreservesLegacyShiftIntervalAndExistingAssignment()
    {
        await using var database = await PostgresTestDatabase.CreateAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261227150000_AddAuditChangedFields", Ct);
        var categoryId = (await db.Database.SqlQuery<int>($"""INSERT INTO "HeroForceCategories" ("Name", "Description", "ColorHex") VALUES ('Historic', '', '') RETURNING "Id" AS "Value" """).ToListAsync(Ct)).Single();
        var shiftId = (await db.Database.SqlQuery<int>($"""INSERT INTO "HeroForceShifts" ("CategoryId", "Title", "Description", "StartTime", "EndTime", "MaxParticipants") VALUES ({categoryId}, 'Historic task', '', {Start.UtcDateTime}, {Start.AddHours(4).UtcDateTime}, 3) RETURNING "Id" AS "Value" """).ToListAsync(Ct)).Single();
        await db.Database.ExecuteSqlInterpolatedAsync($"""INSERT INTO "HeroForceShiftParticipants" ("Id", "ShiftId", "ParticipantId", "SignedUpAt") VALUES (0, {shiftId}, 12345, {Start.UtcDateTime})""", Ct);
        await migrator.MigrateAsync(cancellationToken: Ct);
        var shift = await db.HeroForceShifts.AsNoTracking().SingleAsync(row => row.Id == shiftId, Ct);
        Assert.Equal(Start.UtcDateTime, shift.StartTime);
        Assert.Equal(Start.AddHours(4).UtcDateTime, shift.EndTime);
        Assert.False(shift.UsesTaskStart);
        Assert.Null(shift.StaffingRequestId);
        Assert.Equal(string.Empty, shift.MeetingPlace);
        var assignment = await db.HeroForceShiftParticipants.AsNoTracking().SingleAsync(row => row.ShiftId == shiftId, Ct);
        Assert.Equal(12345, assignment.ParticipantId);
        Assert.Equal(Start.UtcDateTime, assignment.SignedUpAt);
    }

    private sealed class ProgrammeLockAttempt : DbCommandInterceptor
    {
        public TaskCompletionSource<bool> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            System.Data.Common.DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("pg_advisory_xact_lock", StringComparison.Ordinal)) Started.TrySetResult(true);
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    [Fact]
    public void CoordinationUsesDedicatedManagementPermission()
    {
        var policy = Assert.Single(
            typeof(HeroCoordinationController)
                .GetCustomAttributes(typeof(AuthorizeAttribute), false)
                .Cast<AuthorizeAttribute>()
        );
        Assert.Equal("HeroForceManagement", policy.Policy);
    }

    private static async Task<(HeroForceShift, HeroForceShift, HeroForceShift, Participant, Participant)> SeedShifts(
        FastasysDbContext db
    )
    {
        var category = new HeroForceCategory { Name = "Fixture" };
        HeroForceShift Shift(string title, int start, int end) =>
            new()
            {
                Category = category,
                Title = title,
                StartTime = Start.AddHours(start).UtcDateTime,
                EndTime = Start.AddHours(end).UtcDateTime,
                MaxParticipants = 1,
            };
        var first = Shift("First", 0, 2);
        var overlap = Shift("Overlap", 1, 3);
        var next = Shift("Next", 2, 4);
        var volunteer = new Participant { FirstName = "One" };
        var other = new Participant { FirstName = "Two" };
        var ticket = new TicketType { Name = "Synthetic entrance", Kind = TicketKind.Entrance, Day = DateOnly.FromDateTime(Start.UtcDateTime) };
        db.AddRange(first, overlap, next, volunteer, other,
            new ParticipantTicket { Participant = volunteer, TicketType = ticket },
            new ParticipantTicket { Participant = other, TicketType = ticket });
        await db.SaveChangesAsync(Ct);
        return (first, overlap, next, volunteer, other);
    }
}
