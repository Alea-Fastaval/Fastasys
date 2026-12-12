using System.Net.Http.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Fastasys.Tests.testHelpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.Tests;

public class DashboardTests(TestWebApplicationFactory factory) : IClassFixture<TestWebApplicationFactory>
{
    [Fact]
    public async Task DashboardRequiresSignIn()
    {
        using var anonymous = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;
        var rejected = await anonymous.GetAsync("/api/dashboard", ct);
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);

        using var staff = await new TestHelper(factory).CreateClientWithPrivilegeAsync([]);
        var dashboard = await staff.GetFromJsonAsync<DashboardDto>("/api/dashboard", ct);
        Assert.NotNull(dashboard);
    }

    [Fact]
    public async Task CountsActiveSignupsArrivalsAndOrderQuantities()
    {
        var options = new DbContextOptionsBuilder<InfosysDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new InfosysDbContext(options);
        var ct = TestContext.Current.CancellationToken;
        var now = DateTime.UtcNow;
        var start = new DateOnly(2027, 3, 24);
        var controller = new DashboardController(db, Options.Create(new ConventionOptions { Start = start }));

        var empty = await controller.Get(ct);
        Assert.Equal(0, empty.Registrations.Total);
        Assert.Equal(0, empty.CheckIns.Total);
        Assert.Null(empty.Registrations.AverageAge);

        var recent = new Participant { Id = 1, SignedUpAt = now.AddHours(-2), CheckedInAt = now.AddHours(-1), BirthDate = start.AddYears(-10) };
        var earlier = new Participant { Id = 2, SignedUpAt = now.AddDays(-4), CheckedInAt = now.AddHours(-48), BirthDate = start.AddYears(-9) };
        var noShow = new Participant { Id = 3, SignedUpAt = now.AddDays(-8), IsNoShow = true };
        var annulled = new Participant { Id = 4, SignedUpAt = now.AddHours(-1), CheckedInAt = now, IsNoShow = true, IsAnnulled = true };
        db.Participants.AddRange(recent, earlier, noShow, annulled);
        db.ParticipantCategories.AddRange(
            new ParticipantCategory { Id = ParticipantCategory.ParticipantId, Name = "Deltager" },
            new ParticipantCategory { Id = ParticipantCategory.OrganizerId, Name = "Arrangør" }
        );
        db.FoodTypes.Add(new FoodType { Id = 1, Name = "Aftensmad", NameEnglish = "Dinner" });
        var hoodie = new WearType { Id = 1, NameDanish = "Hættetrøje", NameEnglish = "Hoodie" };
        hoodie.Prices.Add(new WearPrice { Id = 1, ParticipantCategoryId = ParticipantCategory.ParticipantId, Price = 300 });
        db.WearTypes.Add(hoodie);
        db.ParticipantFoods.AddRange(
            new ParticipantFood { ParticipantId = 1, FoodTypeId = 1, Date = now.Date, Quantity = 2 },
            new ParticipantFood { ParticipantId = 2, FoodTypeId = 1, Date = now.Date, Quantity = 3 },
            new ParticipantFood { ParticipantId = 4, FoodTypeId = 1, Date = now.Date, Quantity = 9 }
        );
        db.ParticipantWearOrders.AddRange(
            new ParticipantWearOrder { ParticipantId = 1, WearPriceId = 1, Amount = 2, IsReceived = true },
            new ParticipantWearOrder { ParticipantId = 2, WearPriceId = 1, Amount = 1 },
            new ParticipantWearOrder { ParticipantId = 4, WearPriceId = 1, Amount = 9, IsReceived = true }
        );
        await db.SaveChangesAsync(ct);

        var dashboard = await controller.Get(ct);

        Assert.Equal(start, dashboard.Registrations.AgeReferenceDate);
        Assert.Equal(3, dashboard.Registrations.Total);
        Assert.Equal(1, dashboard.Registrations.Last24Hours);
        Assert.Equal(2, dashboard.Registrations.Last7Days);
        Assert.Equal(3, dashboard.Registrations.ByDay.Sum(day => day.Count));
        Assert.Equal(new[] { 3, 0 }, dashboard.Registrations.ByCategory.Select(category => category.Count));
        Assert.Equal(new[] { 1, 1, 0, 0, 0, 0 }, dashboard.Registrations.AgeBands);
        Assert.Equal(1, dashboard.Registrations.UnknownAge);
        Assert.Equal(9.5, dashboard.Registrations.AverageAge);
        Assert.Equal(new DashboardCheckIns(2, 1, 2, 1), dashboard.CheckIns);
        Assert.Equal(5, Assert.Single(dashboard.Food).Ordered);
        // The annulled participant's order is left out
        var wear = Assert.Single(dashboard.Wear);
        Assert.Equal(new DashboardOrderCount(1, "Hættetrøje", "Hoodie", null, 3, 2), wear);
    }
}
