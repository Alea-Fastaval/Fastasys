using Fastasys.ApiService.Modules.Finance.Contracts;
using Fastasys.Modules.Finance.Persistence;
using Fastasys.Modules.OrganizerAreas.Persistence;
using OrganizerArea = Fastasys.ApiService.Data.Entities.OrganizerArea;
using Fastasys.ApiService.Modules.Finance.Domain;
using Fastasys.ApiService.Modules.Finance.Budgets;
using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
using Fastasys.ApiService.Modules.OrganizerAreas.Catalog;
using System.Security.Claims;
using System.Text.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Options;

namespace Fastasys.Tests;

public class FestivalBudgetTests
{
    [PostgresFact]
    public async Task BudgetChangesKeepTheApprovedVersionAndAreScopedToActiveAuthorizedUsers()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var db = new FastasysDbContext(database.Options);
        await using var financeDb = new FinanceDbContext(database.FinanceOptions);
        await db.GetService<IMigrator>().MigrateAsync("20261214123334_AddOrganizerAreaAdministration", ct);
        var area = new OrganizerArea { NameDanish = "Bar" };
        var other = new OrganizerArea { NameDanish = "Infostand" };
        var lead = User("area", "budget_area_edit");
        var reviewer = User("hag", "budget_approve");
        var viewer = User("finance-reader", "accounting_view");
        var unauthorized = User("contact-only", null);
        db.AddRange(area, other);
        foreach (var actor in new[] { lead, reviewer, viewer, unauthorized })
        {
            actor.Id = await PostgresTestDatabase.InsertLegacyUserAsync(db, actor, ct);
            foreach (var link in actor.UserRoles)
            {
                link.UserId = actor.Id;
                db.UserRoles.Add(link);
            }
        }
        await db.SaveChangesAsync(ct);
        // Seed the old schema before the organizer membership discriminator exists.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""INSERT INTO organizer_area_years ("AreaId", "Year", "BudgetSubmitted") VALUES ({area.Id}, 2027, FALSE)""", ct);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO organizer_area_assignments ("AreaId", "Year", "UserId", "Name", "IsHagContact")
            VALUES ({area.Id}, 2027, {lead.Id}, 'Lead', FALSE),
                   ({area.Id}, 2027, {unauthorized.Id}, 'Contact only', FALSE)
            """, ct);
        await db.Database.MigrateAsync(ct);
        await using var areaDb = new OrganizerAreasDbContext(database.OrganizerAreasOptions);
        Assert.True(await areaDb.OrganizerAreaYears.AnyAsync(row => row.AreaId == area.Id && row.Year == 2027, ct));

        var bar = area.Id;
        var id = Guid.NewGuid();
        var line = new BudgetLine(id, "Drift", "Varer", "expense", 120, 70m, "required", "Bemærkning");
        Assert.IsType<ForbidResult>(await As(lead).Get(2027, other.Id, ct));
        Assert.IsType<ForbidResult>(await As(lead).Get(2028, bar, ct));
        Assert.IsType<ForbidResult>(await As(lead).Get(2027, 0, ct));
        Assert.IsType<ForbidResult>(await As(unauthorized).Get(2027, bar, ct));
        Assert.IsType<ForbidResult>(await As(viewer).Change(2027, bar, new(null, "save", [line], null), ct));
        Assert.IsType<BadRequestResult>(await As(lead).Change(2027, bar, new(null, "save", [line, line], null), ct));

        Assert.IsType<ConflictObjectResult>(await As(reviewer).Change(2026, 0, new(null, "submit", [line], null), ct));
        var draft = await Act(lead, null, "save", [line]);
        var submitted = await Act(lead, Stamp(draft), "submit", [line]);
        Assert.IsType<ConflictResult>(await As(lead).Change(2027, bar, new(Stamp(draft), "save", [line], null), ct));
        Assert.IsType<ForbidResult>(await As(lead).Change(2027, bar, new(Stamp(submitted), "approve", null, null), ct));
        var returned = await Act(reviewer, Stamp(submitted), "return", note: "Tjek antallet");
        var resubmitted = await Act(lead, Stamp(returned), "submit", [line]);
        var approved = await Act(reviewer, Stamp(resubmitted), "approve");
        Assert.Equal(8400m, approved.GetProperty("approved").GetProperty("expense").GetDecimal());
        var catalog = new OrganizerAreasController(db, Options.Create(new ConventionOptions { Start = new DateOnly(2027, 3, 24) }), new OrganizerAreaCatalog(areaDb, ParticipantModuleTestServices.Resolve<IAreaUsageFacts>(db, finance: financeDb), ParticipantModuleTestServices.Resolve<IOrganizerAreaPeople>(db)));
        Assert.IsType<ConflictResult>(await catalog.Remove(bar, new("Bar", 2027), ct));
        Assert.False(area.IsArchived);


        var proposal = await Act(lead, Stamp(approved), "revise");
        var amendment = await Act(lead, Stamp(proposal), "submit", [line with { UnitPrice = 80m }]);
        Assert.Equal(8400m, amendment.GetProperty("approved").GetProperty("expense").GetDecimal());
        Assert.Equal(9600m, amendment.GetProperty("proposed").GetProperty("expense").GetDecimal());
        var amended = await Act(reviewer, Stamp(amendment), "approve");
        var corrected = await Act(reviewer, Stamp(amended), "correct", [], "Fjern en fejlagtig post");
        Assert.Equal(0m, corrected.GetProperty("approved").GetProperty("expense").GetDecimal());

        financeDb.ChangeTracker.Clear();
        db.ChangeTracker.Clear();
        var plan = await financeDb.FestivalBudgets.Include(row => row.Revisions).SingleAsync(ct);
        Assert.Equal(3, plan.ApprovedRevision);
        Assert.Equal(3, plan.Revisions.Count(row => row.Action is "approve" or "correct"));
        Assert.Contains("Varer", plan.Revisions.Single(row => row.Action == "approve" && row.Version == 1).Lines);

        lead.IsActive = false;
        db.Attach(lead).Property(user => user.IsActive).IsModified = true;
        await db.SaveChangesAsync(ct);
        Assert.IsType<ForbidResult>(await As(lead).Get(2027, bar, ct));
        var admissions = line with { Id = Guid.NewGuid(), Post = "Indgang", Kind = "income", Quantity = 10, UnitPrice = 100m };
        var reserve = line with { Id = Guid.NewGuid(), Post = "Uforudsete udgifter", Quantity = 1, UnitPrice = 0m };
        var shared = await Act(reviewer, null, "submit", [admissions, reserve], scope: 0);
        var sharedApproved = await Act(reviewer, Stamp(shared), "approve", scope: 0);
        var sharedDraft = await Act(reviewer, Stamp(sharedApproved), "revise", scope: 0);
        await Act(reviewer, Stamp(sharedDraft), "save", [admissions with { Quantity = 12 }], scope: 0);

        var overviewResponse = Assert.IsType<OkObjectResult>(await As(reviewer).List(2027, ct));
        var overview = JsonSerializer.SerializeToElement(overviewResponse.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var sharedSummary = overview.EnumerateArray().Single(row => row.GetProperty("scope").GetProperty("id").GetInt32() == 0);
        var posts = sharedSummary.GetProperty("posts").EnumerateArray().ToArray();
        Assert.Equal(["Indgang", "Uforudsete udgifter"], posts.Select(post => post.GetProperty("name").GetString()).ToArray());
        Assert.Equal(1000m, posts[0].GetProperty("approved").GetProperty("net").GetDecimal());
        Assert.Equal(1200m, posts[0].GetProperty("proposed").GetProperty("net").GetDecimal());
        Assert.Equal(0m, posts[1].GetProperty("approved").GetProperty("net").GetDecimal());
        Assert.Equal(JsonValueKind.Null, posts[1].GetProperty("proposed").ValueKind);
        var unbudgeted = overview.EnumerateArray().Single(row => row.GetProperty("scope").GetProperty("id").GetInt32() == other.Id);
        Assert.Empty(unbudgeted.GetProperty("posts").EnumerateArray());
        Assert.True(unbudgeted.GetProperty("canDraft").GetBoolean());
        return;

        FestivalBudgetController As(User actor) => new(db, Options.Create(new ConventionOptions { Start = new DateOnly(2027, 3, 24) }), ParticipantModuleTestServices.Resolve<IOrganizerAreaFacts>(db), new FinanceBudgets(financeDb))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, actor.Id.ToString())], "test")),
                },
            },
        };

        async Task<JsonElement> Act(User actor, Guid? stamp, string action, BudgetLine[]? lines = null, string? note = null, int? scope = null)
        {
            db.ChangeTracker.Clear();
            var response = Assert.IsType<OkObjectResult>(await As(actor).Change(2027, scope ?? bar, new(stamp, action, lines, note), ct));
            return JsonSerializer.SerializeToElement(response.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }
    }

    private static Guid Stamp(JsonElement result) => result.GetProperty("stamp").GetGuid();

    private static User User(string name, string? privilege)
    {
        var user = new User { Username = name, Email = name + "@example.test", PasswordHash = "not-a-password" };
        if (privilege is not null)
        {
            user.UserRoles.Add(new UserRole
            {
                Role = new Role
                {
                    Name = name,
                    RolePrivileges = [new RolePrivilege { Privilege = new Privilege { Name = privilege, Key = privilege } }],
                },
            });
        }
        return user;
    }
}
