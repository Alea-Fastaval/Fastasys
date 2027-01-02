using Fastasys.ApiService.Modules.Finance.Contracts;
using Fastasys.Modules.Finance.Persistence;
using Fastasys.ApiService.Modules.Finance.Receipts;
using Fastasys.ApiService.Modules.Finance.Domain;
using Fastasys.ApiService.Modules.Finance.Budgets;
using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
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

public class FestivalReceiptsTests
{
    [PostgresFact]
    public async Task PrivateReceiptPostsSplitCostsExactlyOnceAndReimbursementDoesNotChangeTheExpense()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(ct);
        await using var db = new FastasysDbContext(database.Options);
        await using var financeDb = new FinanceDbContext(database.FinanceOptions);
        var finance = new User { Username = "receipt-manager", Email = "receipts@example.test" };
        finance.UserRoles.Add(new UserRole { Role = new Role { Name = "Admin" } });
        var viewer = new User { Username = "receipt-viewer", Email = "viewer@example.test" };
        db.AddRange(finance, viewer);
        await db.SaveChangesAsync(ct);

        var year = 2027;
        var start = new DateOnly(year, 3, 24);
        var options = Options.Create(new ConventionOptions { Start = start });
        var clock = new TestClock(new DateTimeOffset(2027, 3, 27, 12, 0, 0, TimeSpan.Zero));
        var expenseA = new BudgetLine(Guid.NewGuid(), "Drikkevarer", "Juice", "expense", 1, 1500m, "required", null);
        var expenseB = new BudgetLine(Guid.NewGuid(), "Drift", "Fragt", "expense", 1, 400m, "required", null);
        var budget = new FestivalBudgetController(db, options, ParticipantModuleTestServices.Resolve<IOrganizerAreaFacts>(db), new FinanceBudgets(financeDb)) { ControllerContext = Context(finance.Id) };
        var proposed = Payload(await budget.Change(year, 0, new(null, "submit", [expenseA, expenseB], null), ct));
        var approved = Payload(await budget.Change(year, 0, new(Stamp(proposed), "approve", null, null), ct));

        var receipts = new FestivalReceiptsController(db, options, clock, ParticipantModuleTestServices.Resolve<IOrganizerAreaFacts>(db), new FinanceReceipts(financeDb)) { ControllerContext = Context(finance.Id) };
        var privateViewer = new FestivalReceiptsController(db, options, clock, ParticipantModuleTestServices.Resolve<IOrganizerAreaFacts>(db), new FinanceReceipts(financeDb)) { ControllerContext = Context(viewer.Id) };
        var input = new ReceiptInput(null, start, "Kvittering fra baren", "Testperson", null, 600m, true,
            [new(0, expenseA.Id, 400m), new(0, expenseB.Id, 200m)]);
        Assert.IsType<ForbidResult>(await privateViewer.Create(year, input, ct));
        Assert.IsType<ForbidResult>(await privateViewer.List(year, ct));

        var receipt = Payload(await receipts.Create(year, input, ct));
        var id = receipt.GetProperty("id").GetInt32();
        Assert.Equal(0m, await Booked());
        Assert.IsType<BadRequestResult>(await receipts.Change(year, id, new(Stamp(receipt), "post", null, null), ct));
        await using var bytes = new MemoryStream("%PDF-1.4\n%%EOF"u8.ToArray());
        var file = new FormFile(bytes, 0, bytes.Length, "file", "test.pdf");
        receipt = Payload(await receipts.Attach(year, id, Stamp(receipt), file, ct));
        Assert.IsType<ForbidResult>(await privateViewer.Download(year, id, ct));
        var download = Assert.IsType<FileContentResult>(await receipts.Download(year, id, ct));
        Assert.EndsWith(".pdf", download.FileDownloadName);
        Assert.Equal("application/octet-stream", download.ContentType);

        // A draft's allocation is tied to the approved budget version. A correction cannot silently
        // approve stale receipt allocations, even when the same budget line IDs remain.
        var corrected = Payload(await budget.Change(year, 0,
            new(Stamp(approved), "correct", [expenseA with { UnitPrice = 1600m }, expenseB], "Correct amount"), ct));
        Assert.IsType<ConflictResult>(await receipts.Change(year, id, new(Stamp(receipt), "post", null, null), ct));
        Assert.Equal(0m, await Booked());
        receipt = Payload(await receipts.Edit(year, id, input with { Stamp = Stamp(receipt) }, ct));
        Assert.All(await financeDb.FestivalReceiptAllocations.AsNoTracking().Where(row => row.ReceiptId == id).ToListAsync(ct),
            row => Assert.Equal(corrected.GetProperty("version").GetInt32(), row.BudgetVersion));

        var draftStamp = Stamp(receipt);
        receipt = Payload(await receipts.Change(year, id, new(draftStamp, "post", null, null), ct));
        Assert.IsType<ConflictResult>(await receipts.Change(year, id, new(draftStamp, "post", null, null), ct));
        Assert.IsType<ConflictResult>(await receipts.Edit(year, id, input with { Stamp = Stamp(receipt) }, ct));
        Assert.Equal(600m, await Booked());
        var overview = Payload(await budget.List(year, ct));
        var posted = overview.EnumerateArray().Single(row => row.GetProperty("scope").GetProperty("id").GetInt32() == 0)
            .GetProperty("posts").EnumerateArray().ToArray();
        Assert.Equal(400m, posted.Single(row => row.GetProperty("name").GetString() == "Drikkevarer").GetProperty("bookedExpense").GetDecimal());
        Assert.Equal(200m, posted.Single(row => row.GetProperty("name").GetString() == "Drift").GetProperty("bookedExpense").GetDecimal());
        receipt = Payload(await receipts.Change(year, id, new(Stamp(receipt), "reimburse", null, start.AddDays(1)), ct));
        Assert.Equal(600m, await Booked());
        Assert.IsType<ConflictResult>(await receipts.Change(year, id, new(Stamp(receipt), "reimburse", null, start.AddDays(1)), ct));
        Assert.IsType<ConflictResult>(await receipts.Change(year, id, new(Stamp(receipt), "void", "Already reimbursed", null), ct));

        var other = Payload(await receipts.Create(year, input with { IsPersonalExpense = false }, ct));
        var otherId = other.GetProperty("id").GetInt32();
        using var duplicate = new MemoryStream(bytes.ToArray());
        other = Payload(await receipts.Attach(year, otherId, Stamp(other), new FormFile(duplicate, 0, duplicate.Length, "file", "test.pdf"), ct));
        other = Payload(await receipts.Change(year, otherId, new(Stamp(other), "post", null, null), ct));
        Assert.Equal(1200m, await Booked());
        other = Payload(await receipts.Change(year, otherId, new(Stamp(other), "void", "Fejlagtigt registreret", null), ct));
        Assert.Equal(600m, await Booked());
        Assert.Equal("Fejlagtigt registreret", other.GetProperty("voidReason").GetString());

        Task<decimal> Booked() => financeDb.FestivalReceiptAllocations.Where(row =>
            row.Receipt.PostedAtUtc.HasValue && !row.Receipt.VoidedAtUtc.HasValue).SumAsync(row => row.Amount, ct);
    }

    private static JsonElement Payload(IActionResult result) =>
        JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(result).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    private static Guid Stamp(JsonElement item) => item.GetProperty("stamp").GetGuid();
    private static ControllerContext Context(int id) => new()
    {
        HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id.ToString())], "test")),
        },
    };
    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
