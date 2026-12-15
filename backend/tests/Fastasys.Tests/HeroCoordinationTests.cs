using System.Text.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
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

    [Fact]
    public async Task RealSignupCategoryAndShiftAreLinkedWithoutRewritingLegacyRows()
    {
        await using var db = MemoryDb();
        await db.Database.EnsureCreatedAsync(Ct);
        db.HeroForceCategories.Add(new HeroForceCategory { Name = "Legacy" });
        await db.SaveChangesAsync(Ct);
        var controller = new HeroCoordinationController(db, TimeProvider.System);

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
        var controller = new HeroCoordinationController(db, TimeProvider.System);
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
        var controller = new HeroCoordinationController(db, TimeProvider.System);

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
        await using var database = await PostgresTestDatabase.CreateAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        await db.Database.MigrateAsync(Ct);
        var (first, _, _, volunteer, other) = await SeedShifts(db);
        await using var a = new FastasysDbContext(database.Options);
        await using var b = new FastasysDbContext(database.Options);
        var outcome = await Task.WhenAll(
            new HeroCoordinationController(a, TimeProvider.System).Assign(first.Id, new(volunteer.Id), Ct),
            new HeroCoordinationController(b, TimeProvider.System).Assign(first.Id, new(other.Id), Ct)
        );
        Assert.Single(outcome.OfType<NoContentResult>());
        Assert.Single(outcome.OfType<ConflictObjectResult>());
        Assert.Equal(1, await db.HeroForceShiftParticipants.CountAsync(row => row.ShiftId == first.Id, Ct));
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
