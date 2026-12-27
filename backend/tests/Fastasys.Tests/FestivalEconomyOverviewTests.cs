using Fastasys.ApiService.Modules.Finance.Reporting;
using Fastasys.ApiService.Modules.Finance.Domain;
using Fastasys.ApiService.Modules.Finance.Budgets;
using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
using Fastasys.ApiService.Modules.Payments.Contracts;
using System.Security.Claims;
using System.Text.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.Tests;

public class FestivalEconomyOverviewTests
{
    [PostgresFact]
    public async Task HistoryAndActualExpensesOnlyUseApprovedBudgetsAndUnreversedReceipts()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var db = new FastasysDbContext(database.Options);
        await db.Database.MigrateAsync(ct);
        var manager = new User { Username = "overview-hag", Email = "overview-hag@example.test" };
        manager.UserRoles.Add(new UserRole { Role = new Role { Name = "Admin" } });
        var ordinary = new User { Username = "overview-denied", Email = "overview-denied@example.test" };
        db.AddRange(manager, ordinary);
        await db.SaveChangesAsync(ct);
        var options = Options.Create(new ConventionOptions { Start = new DateOnly(2027, 3, 24) });
        var dashboard = new FestivalEconomyOverviewController(db, options, ParticipantModuleTestServices.Resolve<IPaymentLedgerFacts>(db), ParticipantModuleTestServices.Resolve<IOrganizerAreaFacts>(db)) { ControllerContext = Principal(ordinary.Id) };
        Assert.IsType<ForbidResult>(await dashboard.Get(ct));
        dashboard.ControllerContext = Principal(manager.Id);
        var editor = new FestivalBudgetController(db, options, ParticipantModuleTestServices.Resolve<IOrganizerAreaFacts>(db)) { ControllerContext = Principal(manager.Id) };
        var line = new BudgetLine(Guid.NewGuid(), "Drikkevarer", "Juice", "expense", 10, 90m, "required", null);
        var income = line with { Id = Guid.NewGuid(), Post = "Indgang", Title = "Billet", Kind = "income", Quantity = 10, UnitPrice = 120m };
        await Approve(2026, [line with { Id = Guid.NewGuid(), Post = "Barindkøb", Quantity = 3 }]);
        var stamp = await Approve(2027, [line, income]);
        var draft = Payload(await editor.Change(2027, 0, new(stamp, "revise", null, null), ct));
        await editor.Change(2027, 0, new(draft.GetProperty("stamp").GetGuid(), "save", [line with { UnitPrice = 1000m }], null), ct);

        var date = new DateOnly(2027, 3, 24);
        db.FestivalReceipts.AddRange(
            Receipt(date, 300m, true, false), Receipt(date, 50m, true, true), Receipt(date, 25m, false, false));
        var payer = new Participant { Id = 9873, FirstName = "private example", AmountPaid = 99999 };
        db.Participants.Add(payer);
        await db.SaveChangesAsync(ct);
        db.ParticipantBankPayments.AddRange(
            new ParticipantBankPayment
            {
                ParticipantId = payer.Id,
                FestivalYear = 2027,
                BookingDate = new DateOnly(2026, 12, 14),
                BankReference = "DASHBOARD-1",
                NormalizedReference = "DASHBOARD-1",
                Amount = 350,
                BankFee = 12m,
                RecordedBy = manager.Id,
                RecordedAt = DateTime.UtcNow
            },
            new ParticipantBankPayment
            {
                ParticipantId = payer.Id,
                FestivalYear = 2027,
                BookingDate = new DateOnly(2026, 12, 14),
                BankReference = "DASHBOARD-2",
                NormalizedReference = "DASHBOARD-2",
                Amount = 100,
                ReversedAt = DateTime.UtcNow,
                ReversedBy = manager.Id,
                ReversalReason = "Test correction",
                RecordedBy = manager.Id,
                RecordedAt = DateTime.UtcNow
            });
        await db.SaveChangesAsync(ct);
        var result = Payload(await dashboard.Get(ct));
        Assert.Equal(2027, result.GetProperty("activeYear").GetInt32());
        var years = result.GetProperty("years").EnumerateArray().ToArray();
        Assert.Equal([2027, 2026], years.Select(row => row.GetProperty("year").GetInt32()).ToArray());
        var newest = years[0];
        Assert.Equal(350m, newest.GetProperty("manualBankPayments").GetDecimal());
        Assert.Equal(JsonValueKind.Null, years[1].GetProperty("manualBankPayments").ValueKind);
        Assert.DoesNotContain("DASHBOARD-1", result.GetRawText());
        Assert.Equal(1, newest.GetProperty("receiptCount").GetInt32());
        var currentPosts = newest.GetProperty("posts").EnumerateArray().ToArray();
        var drinks = currentPosts.Single(row => row.GetProperty("name").GetString() == "Drikkevarer");
        Assert.Equal(900m, drinks.GetProperty("budgetExpense").GetDecimal());
        Assert.Equal(300m, drinks.GetProperty("bookedExpense").GetDecimal());
        Assert.Equal(1200m, currentPosts.Single(row => row.GetProperty("name").GetString() == "Indgang").GetProperty("budgetIncome").GetDecimal());
        var budget = Payload(await editor.List(2027, ct)).EnumerateArray().Single(item => item.GetProperty("scope").GetProperty("id").GetInt32() == 0);
        var budgetPosts = budget.GetProperty("posts").EnumerateArray().ToArray();
        Assert.Equal(300m, budgetPosts.Single(row => row.GetProperty("name").GetString() == "Drikkevarer").GetProperty("bookedExpense").GetDecimal());
        Assert.DoesNotContain(budgetPosts, row => row.GetProperty("name").GetString() == "Tidligere navn");
        var scenario = Payload(await dashboard.ScenarioBaseline(ct));
        Assert.Equal(2026, scenario.GetProperty("baselineYear").GetInt32());
        Assert.Equal(270m, scenario.GetProperty("lines").EnumerateArray().Single().GetProperty("quantity").GetInt32() *
            scenario.GetProperty("lines").EnumerateArray().Single().GetProperty("unitPrice").GetDecimal());
        var historic = years[1].GetProperty("posts").EnumerateArray().Single();
        Assert.Equal("Barindkøb", historic.GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, historic.GetProperty("bookedExpense").ValueKind);
        Assert.Equal(90m, newest.GetProperty("scenarioLines").EnumerateArray().Single(row => row.GetProperty("title").GetString() == "Juice").GetProperty("unitPrice").GetDecimal());
        Assert.DoesNotContain("private example", result.GetRawText());

        FestivalReceipt Receipt(DateOnly when, decimal amount, bool posted, bool reversed) => new()
        {
            Year = when.Year,
            Date = when,
            Description = "private example",
            Purchaser = "private example",
            Amount = amount,
            PostedAtUtc = posted ? DateTime.UtcNow : null,
            VoidedAtUtc = reversed ? DateTime.UtcNow : null,
            Allocations = [new FestivalReceiptAllocation { ScopeId = 0, BudgetLineId = line.Id, Post = "Tidligere navn", LineTitle = line.Title, Amount = amount }],
        };

        async Task<Guid> Approve(int year, BudgetLine[] lines)
        {
            var atThatFestival = new FestivalBudgetController(db, Options.Create(new ConventionOptions { Start = new DateOnly(year, 3, 24) }), ParticipantModuleTestServices.Resolve<IOrganizerAreaFacts>(db))
            { ControllerContext = Principal(manager.Id) };
            var proposal = Payload(await atThatFestival.Change(year, 0, new(null, "submit", lines, null), ct));
            var approved = Payload(await atThatFestival.Change(year, 0, new(proposal.GetProperty("stamp").GetGuid(), "approve", null, null), ct));
            return approved.GetProperty("stamp").GetGuid();
        }
    }

    private static JsonElement Payload(IActionResult result) =>
        JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(result).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    private static ControllerContext Principal(int userId) => new()
    {
        HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.ToString())], "test")),
        },
    };
}
