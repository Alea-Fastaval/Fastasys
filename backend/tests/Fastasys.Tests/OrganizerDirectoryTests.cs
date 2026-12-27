using Fastasys.ApiService.Modules.OrganizerAreas.Directory;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Tests;

public class OrganizerDirectoryTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<FastasysDbContext> CreateDb()
    {
        var db = new FastasysDbContext(new DbContextOptionsBuilder<FastasysDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);
        await db.Database.EnsureCreatedAsync(Ct);
        db.Participants.AddRange(
            new Participant { Id = 1, FirstName = "Anna", Nickname = "Annie", CategoryId = ParticipantCategory.OrganizerId, OrganizerAreaId = 1 },
            new Participant { Id = 2, FirstName = "Bo", CategoryId = ParticipantCategory.OrganizerId, ReportsToOrganizerId = 1 },
            new Participant { Id = 3, FirstName = "Excluded participant" },
            new Participant { Id = 4, FirstName = "Former organizer", CategoryId = ParticipantCategory.OrganizerId, IsAnnulled = true, ReportsToOrganizerId = 2 },
            new Participant { Id = 5, FirstName = "Cita", CategoryId = ParticipantCategory.OrganizerId, ReportsToOrganizerId = 4 }
        );
        await db.SaveChangesAsync(Ct);
        return db;
    }

    [Fact]
    public async Task DirectoryShowsOnlyActiveOrganizersAndTheirVisibleSupervisor()
    {
        await using var db = await CreateDb();
        var rows = await new OrganizerDirectoryController(db).List(Ct);
        Assert.Equal([1, 2, 5], rows.Select(row => row.Id));
        Assert.Equal("Annie", rows[0].Name);
        Assert.Equal(1, rows[0].AreaId);
        Assert.Equal(1, rows[1].ReportsToId);
        Assert.Null(rows[2].ReportsToId);
    }

    [Fact]
    public async Task CanSetAndClearTitleAndSupervisor()
    {
        await using var db = await CreateDb();
        var directory = new OrganizerDirectoryController(db);
        Assert.IsType<NoContentResult>(await directory.Update(2, new("  Kitchen lead  ", 1), Ct));
        var row = Assert.Single(await directory.List(Ct), p => p.Id == 2);
        Assert.Equal("Kitchen lead", row.Title);
        Assert.Equal(1, row.ReportsToId);
        Assert.IsType<NoContentResult>(await directory.Update(2, new("  ", null), Ct));
        row = Assert.Single(await directory.List(Ct), p => p.Id == 2);
        Assert.Null(row.Title);
        Assert.Null(row.ReportsToId);
    }

    [Fact]
    public async Task RejectsSelfIndirectAndLatentCyclesAndInvalidOrganizers()
    {
        await using var db = await CreateDb();
        var directory = new OrganizerDirectoryController(db);
        Assert.IsType<BadRequestObjectResult>(await directory.Update(1, new(null, 1), Ct));
        Assert.IsType<BadRequestObjectResult>(await directory.Update(1, new(null, 2), Ct));
        Assert.IsType<BadRequestObjectResult>(await directory.Update(1, new(null, 5), Ct));
        Assert.IsType<BadRequestObjectResult>(await directory.Update(2, new(null, 3), Ct));
        Assert.IsType<BadRequestObjectResult>(await directory.Update(2, new(null, 4), Ct));
        Assert.IsType<NotFoundResult>(await directory.Update(3, new(null, 1), Ct));
    }

    [PostgresFact]
    public async Task OpposingReportingEditsCannotBothCommit()
    {
        await using var database = await PostgresTestDatabase.CreateAsync(Ct);
        await using (var seed = new FastasysDbContext(database.Options))
        {
            await seed.Database.MigrateAsync(Ct);
            seed.Participants.AddRange(
                new Participant { Id = 9871, FirstName = "First", CategoryId = ParticipantCategory.OrganizerId },
                new Participant { Id = 9872, FirstName = "Second", CategoryId = ParticipantCategory.OrganizerId });
            await seed.SaveChangesAsync(Ct);
        }

        await using var first = new FastasysDbContext(database.Options);
        await using var second = new FastasysDbContext(database.Options);
        var results = await Task.WhenAll(
            new OrganizerDirectoryController(first).Update(9871, new(null, 9872), Ct),
            new OrganizerDirectoryController(second).Update(9872, new(null, 9871), Ct));
        Assert.Single(results.OfType<NoContentResult>());
        Assert.Single(results, result => result is ConflictObjectResult or BadRequestObjectResult);

        await using var verify = new FastasysDbContext(database.Options);
        var links = await verify.Participants.AsNoTracking().Where(p => p.Id == 9871 || p.Id == 9872)
            .Select(p => p.ReportsToOrganizerId).ToArrayAsync(Ct);
        Assert.Single(links, link => link.HasValue);
    }

    [Fact]
    public void DirectoryRequiresParticipantViewAndEditsRequireManagement()
    {
        var type = typeof(OrganizerDirectoryController);
        Assert.Equal("ParticipantView", Assert.Single(type.GetCustomAttributes(typeof(AuthorizeAttribute), false).Cast<AuthorizeAttribute>()).Policy);
        Assert.Equal("ParticipantManagement", Assert.Single(type.GetMethod("Update")!.GetCustomAttributes(typeof(AuthorizeAttribute), false)
            .Cast<AuthorizeAttribute>()).Policy);
    }
}
