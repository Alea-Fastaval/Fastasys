using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.HeroForce.Coordination;
using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
using Fastasys.ApiService.Modules.HeroForce.Contracts;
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
using Npgsql;

namespace Fastasys.Tests;

public class HeroCoordinationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset Start = new(2027, 3, 25, 9, 0, 0, TimeSpan.Zero);

    private static FastasysDbContext MemoryDb() =>
        new(new DbContextOptionsBuilder<FastasysDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static ServiceProvider AssignmentServices(FastasysDbContext db) =>
        new ServiceCollection()
            .AddSingleton(db)
            .AddSingleton(TimeProvider.System)
            .AddFastasysModules()
            .BuildServiceProvider();

    private static HeroCoordinationController Controller(FastasysDbContext db, IServiceProvider services) =>
        new(db, services.GetRequiredService<AssignParticipant>(), services.GetRequiredService<UpdateHeroShift>());

    [Fact]
    public async Task RealSignupCategoryAndShiftAreLinkedWithoutRewritingLegacyRows()
    {
        await using var db = MemoryDb();
        await db.Database.EnsureCreatedAsync(Ct);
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

    [Fact]
    public async Task StaffingRejectsOverlapsAndOverfillingButAllowsBackToBackTasks()
    {
        await using var db = MemoryDb();
        await db.Database.EnsureCreatedAsync(Ct);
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

    [Theory]
    [InlineData(PostgresErrorCodes.SerializationFailure, true)]
    [InlineData(PostgresErrorCodes.ForeignKeyViolation, false)]
    public async Task AssignmentOnlyTranslatesExpectedWrappedDatabaseConflicts(string sqlState, bool expectedConflict)
    {
        var failure = new AssignmentSaveFailure(sqlState);
        var options = new DbContextOptionsBuilder<FastasysDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .AddInterceptors(failure)
            .Options;
        await using var db = new FastasysDbContext(options);
        await db.Database.EnsureCreatedAsync(Ct);
        var (shift, _, _, volunteer, _) = await SeedShifts(db);
        using var services = AssignmentServices(db);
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
    public async Task AssignmentUsesActivityOwnedPrimaryPeriodsAndKeepsExistingRowsOnRejection()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var (shift, _, _, volunteer, other) = await SeedShifts(db);
        var room = new Room { Name = "Reference slice room" };
        var designer = new Participant { FirstName = "Designer", OrganizerAreaId = OrganizerAreaIds.BoardGameDesignerId };
        db.Participants.Add(designer);

        Schedule MakeSchedule(string title, DateTime start, DateTime end, bool exclusive = true) => new()
        {
            Activity = new Activity { Title = title, IsTimeExclusive = exclusive },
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
        // Keep the existing primary-only Hero Force behavior in this refactor. #306
        // will deliberately change the conflict rule to account for every block.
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
        var revised = original with { Title = "Updated task", Capacity = 3, End = Start.AddHours(1), CategoryId = taskCategory.Id };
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

    [Fact]
    public async Task AssignmentRouteUsesRegisteredModuleServicesAndExistingAuthorization()
    {
        await using var factory = new TestWebApplicationFactory();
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
        db.AddRange(first, overlap, next, volunteer, other);
        await db.SaveChangesAsync(Ct);
        return (first, overlap, next, volunteer, other);
    }
}
