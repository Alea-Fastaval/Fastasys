using Fastasys.ApiService.Modules.Payments.Outstanding;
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

public class OutstandingPaymentsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static FastasysDbContext MemoryDb() => new(new DbContextOptionsBuilder<FastasysDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    [Fact]
    public async Task GeneralParticipantAccessCannotReadIdentifiablePaymentData()
    {
        await using var db = MemoryDb();
        Assert.IsType<ForbidResult>((await Controller(db, "participant_view").Get(Ct)).Result);
    }

    [Fact]
    public async Task OutstandingMatchesSignupChargesAndFiltersAnnulledAndSettledAccounts()
    {
        await using var db = MemoryDb();
        await db.Database.EnsureCreatedAsync(Ct);
        await VerifyFixture(db);
    }

    [PostgresFact]
    public async Task OutstandingProjectionRunsAgainstPostgres()
    {
        await using var database = await PostgresTestDatabase.CreateAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        await db.Database.MigrateAsync(Ct);
        await VerifyFixture(db);
    }

    private static OutstandingPaymentsController Controller(FastasysDbContext db, string privilege)
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim("privilege", privilege)], "test"));
        return new OutstandingPaymentsController(db, ParticipantModuleTestServices.Resolve<IPaymentPriceFacts>(db))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } },
        };
    }

    private static async Task VerifyFixture(FastasysDbContext db)
    {
        var outstanding = new Participant { FirstName = "Test", Nickname = "Volunteer", AmountPaid = 80, CheckInBalance = 20, OriginalPrice = 999, FinancialSupport = true };
        var settled = new Participant { FirstName = "Settled", AmountPaid = 100 };
        var overpaid = new Participant { FirstName = "Overpaid", AmountPaid = 120 };
        var annulled = new Participant { FirstName = "Cancelled", IsAnnulled = true };
        var day = new DateTime(2027, 3, 25, 0, 0, 0, DateTimeKind.Utc);
        var ticket = new TicketType { Name = "Entry", Price = 100, Kind = TicketKind.Entrance, Day = DateOnly.FromDateTime(day) };
        var meal = new FoodType { Name = "Morgenmad", MealPeriod = MealPeriod.Breakfast, Price = 30.50m };
        var wish = new Schedule { Activity = new Activity { Title = "Wish", Price = 20 }, StartTime = day.AddHours(10), EndTime = day.AddHours(12) };
        var cancelled = new Schedule { Activity = new Activity { Title = "Cancelled", Price = 40 }, StartTime = day.AddHours(10), EndTime = day.AddHours(12), CancelledAt = day };
        db.AddRange(
            new ParticipantTicket { Participant = outstanding, TicketType = ticket },
            new ParticipantTicket { Participant = settled, TicketType = ticket },
            new ParticipantTicket { Participant = overpaid, TicketType = ticket },
            new ParticipantTicket { Participant = annulled, TicketType = ticket },
            new ParticipantFood { Participant = outstanding, FoodType = meal, Date = day, Quantity = 3 },
            new ScheduleSignup { Participant = outstanding, Schedule = wish, Role = RunSeatRole.Player },
            new ScheduleSignup { Participant = outstanding, Schedule = wish, Role = RunSeatRole.GameMaster },
            new ScheduleSignup { Participant = outstanding, Schedule = cancelled, Role = RunSeatRole.Player },
            new Payment { Participant = outstanding, Amount = 9999m, Status = PaymentStatus.Completed, TransactionId = "fixture-payment" }
        );
        await db.SaveChangesAsync(Ct);

        var report = (await Controller(db, "accounting_edit").Get(Ct)).Value;
        Assert.NotNull(report);
        Assert.Equal(70.50m, report.TotalDifference);
        Assert.Equal(new OutstandingPaymentRow(outstanding.Id, "Volunteer", 150.50m, 80, 70.50m), Assert.Single(report.Rows));
    }
}
