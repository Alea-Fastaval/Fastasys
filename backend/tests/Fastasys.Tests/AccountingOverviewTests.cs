using Fastasys.Modules.Outlets.Persistence;
using Fastasys.ApiService.Modules.Outlets.History;
using Fastasys.ApiService.Modules.Outlets.Contracts;
using Fastasys.ApiService.Modules.Finance.Reporting;
using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Wear.Contracts;
using System.Security.Claims;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Tests;

public class AccountingOverviewTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static FastasysDbContext MemoryDb() => new(new DbContextOptionsBuilder<FastasysDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static AccountingOverviewController Controller(FastasysDbContext db, OutletsDbContext outlets, string privilege)
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim("privilege", privilege)], "test"));
        return new AccountingOverviewController(db, ParticipantModuleTestServices.Resolve<IWearOrderFacts>(db), ParticipantModuleTestServices.Resolve<IPaymentLedgerFacts>(db), ParticipantModuleTestServices.Resolve<IParticipantTicketFacts>(db), ParticipantModuleTestServices.Resolve<IParticipantFoodPriceFacts>(db), ParticipantModuleTestServices.Resolve<IActivityPriceFacts>(db), new OutletSalesHistory(outlets))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } },
        };
    }

    [Fact]
    public async Task GeneralParticipantAccessDoesNotRevealTheAccountingReport()
    {
        await using var db = MemoryDb();
        await using var outlets = new OutletsDbContext(new DbContextOptionsBuilder<OutletsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        Assert.IsType<ForbidResult>((await Controller(db, outlets, "participant_view").Get(Ct)).Result);
    }

    [Fact]
    public async Task AmountsReconcileWithoutCountingMockPaymentsOrUnassignedActivities()
    {
        await using var db = MemoryDb();
        await db.Database.EnsureCreatedAsync(Ct);
        await using var outlets = new OutletsDbContext(new DbContextOptionsBuilder<OutletsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await VerifyFixture(db, outlets);
    }

    [PostgresFact]
    public async Task AccountingProjectionRunsAgainstPostgres()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        await using var outlets = new OutletsDbContext(database.OutletsOptions);
        await VerifyFixture(db, outlets);
    }

    private static async Task VerifyFixture(FastasysDbContext db, OutletsDbContext outlets)
    {
        var person = new Participant { FirstName = "Test", FinancialSupport = true, AmountPaid = 200, CheckInBalance = 25 };
        var annulled = new Participant { FirstName = "Annulled", IsAnnulled = true, AmountPaid = 50 };
        var day = new DateTime(2027, 3, 25, 0, 0, 0, DateTimeKind.Utc);
        var room = new Room { Name = "Fixture room" };
        var entree = new TicketType { Name = "Entry", Price = 100, Kind = TicketKind.Entrance, Day = DateOnly.FromDateTime(day) };
        var donation = new TicketType { Name = "Rig onkel 500", Price = 500, Kind = TicketKind.RichUncle, Day = DateOnly.FromDateTime(day) };
        var meal = new FoodType { Name = "Morgenmad", NameEnglish = "Breakfast", MealPeriod = MealPeriod.Breakfast, Price = 17.50m };
        var wearPrice = new WearPrice { WearType = new WearType { NameDanish = "Skjorte", NameEnglish = "Shirt" }, ParticipantCategoryId = ParticipantCategory.ParticipantId, Price = 75 };
        var schedule = new Schedule { Activity = new Activity { Title = "Play", Price = 20 }, StartTime = day.AddHours(10), EndTime = day.AddHours(12) };
        var cancelled = new Schedule { Activity = new Activity { Title = "Cancelled", Price = 30 }, StartTime = day.AddHours(10), EndTime = day.AddHours(12), CancelledAt = day };
        var outlet = new SalesOutlet { Name = "Test café", NormalizedName = "test café" };
        db.AddRange(
            new ParticipantTicket { Participant = person, TicketType = entree },
            new ParticipantTicket { Participant = person, TicketType = donation },
            new ParticipantTicket { Participant = annulled, TicketType = entree },
            new ParticipantFood { Participant = person, FoodType = meal, Date = day, Quantity = 3 },
            new ParticipantWearOrder { Participant = person, WearPrice = wearPrice, Amount = 2 },
            new RunSeat { Participant = person, Run = new Run { Room = room, Number = 1, Schedule = schedule }, SeatNumber = 1, Role = RunSeatRole.Player },
            new RunSeat { Participant = person, Run = new Run { Room = room, Number = 1, Schedule = cancelled }, SeatNumber = 1, Role = RunSeatRole.Player },
            new ScheduleSignup { Participant = person, Schedule = schedule, Role = RunSeatRole.Player },
            new Payment { Participant = person, Amount = 9999m, Status = PaymentStatus.Completed, TransactionId = "fixture-payment" }
        );
        await db.SaveChangesAsync(Ct);
        outlets.Sales.Add(new Sale { Product = new Product { Name = "Cake", Price = 99, Outlet = outlet }, Quantity = 2, TotalAmount = 49.75m });
        await outlets.SaveChangesAsync(Ct);

        var report = (await Controller(db, outlets, "accounting_view").Get(Ct)).Value;
        Assert.NotNull(report);
        Assert.Equal(787.50m, report.ChargeTotal);
        Assert.Equal(250m, report.RecordedParticipantPayments);
        Assert.Equal(49.75m, report.RecordedSalesTotal);
        Assert.Equal(new AccountingLine("Donations", "Rig onkel 500", null, 1, 500m), Assert.Single(report.Charges, row => row.Category == "Donations"));
        Assert.Equal(-35m, Assert.Single(report.Charges, row => row.Category == "FoodSupport").Amount);
        Assert.Equal(20m, Assert.Single(report.Charges, row => row.Category == "Activities").Amount);
        Assert.Equal(150m, Assert.Single(report.Charges, row => row.Category == "Wear").Amount);
    }
}
