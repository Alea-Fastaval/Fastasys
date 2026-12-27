using Fastasys.ApiService.Modules.Outlets.Contracts;
using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Wear.Contracts;
using System.Data;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Finance.Reporting;

public sealed record AccountingLine(string Category, string Name, string? NameEnglish, int Quantity, decimal Amount);
public sealed record AccountingOverview(
    IReadOnlyList<AccountingLine> Charges,
    decimal ChargeTotal,
    decimal RecordedParticipantPayments,
    IReadOnlyList<AccountingLine> Sales,
    decimal RecordedSalesTotal
);

[ApiController]
[Route("api/accounting-overview")]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AccountingOverviewController(FastasysDbContext db, IWearOrderFacts wearFacts, IPaymentLedgerFacts payments, IParticipantTicketFacts ticketFacts, IParticipantFoodPriceFacts foodFacts, IActivityPriceFacts activityFacts, IOutletAccountingFacts outletFacts) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<AccountingOverview>> Get(CancellationToken ct)
    {
        if (!AccountingAccess.CanView(User)) return Forbid();

        // Keep all of the sections on one database snapshot, rather than mixing totals from different saves.
        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct)
            : null;

        var charges = new List<AccountingLine>();
        var tickets = await ticketFacts.ReadAccountingAsync(ct);
        charges.AddRange(tickets.Select(t => new AccountingLine(TicketCategory(t.Kind), t.Name, null, t.Quantity, t.Amount)));

        var wear = await wearFacts.ReadAccountingAsync(ct);
        charges.AddRange(wear.Select(row => new AccountingLine(
            "Wear", row.NameDanish + " · " + row.Category,
            string.IsNullOrWhiteSpace(row.NameEnglish) ? null : row.NameEnglish + " · " + row.Category,
            row.Quantity, row.Amount
        )));

        foreach (var row in await foodFacts.ReadAccountingAsync(ct))
        {
            charges.Add(new("Food", row.Name, row.NameEnglish, row.Quantity, row.Gross));
            if (row.Discount > 0)
                charges.Add(new("FoodSupport", row.Name, row.NameEnglish, row.DiscountQuantity, -row.Discount));
        }

        charges.AddRange((await activityFacts.ReadAccountingAsync(ct))
            .Select(row => new AccountingLine("Activities", row.Name, row.NameEnglish, row.Quantity, row.Amount)));

        // AmountPaid already includes any check-in settlement. Mock provider transactions are not receipts.
        var bookedPayments = await payments.ReadBookedPaymentsAsync(ct);

        // Outlet sales use the amount recorded on the sale, not today's product price. Do not mix with participant
        // collection: there is no ledger allocating receipts to booking items or reconciling the two sources.
        var sales = (await outletFacts.ReadAsync(ct))
            .Select(row => new AccountingLine(row.Outlet, row.Product, null, row.Quantity, row.Amount)).ToList();
        var grouped = Group(charges);
        if (tx is not null) await tx.CommitAsync(ct);

        return new AccountingOverview(grouped, grouped.Sum(x => x.Amount), bookedPayments, Group(sales), sales.Sum(x => x.Amount));
    }

    private static IReadOnlyList<AccountingLine> Group(IEnumerable<AccountingLine> lines) =>
        lines.GroupBy(x => (x.Category, x.Name, x.NameEnglish))
            .Select(g => new AccountingLine(g.Key.Category, g.Key.Name, g.Key.NameEnglish, g.Sum(x => x.Quantity), g.Sum(x => x.Amount)))
            .OrderBy(x => x.Category, StringComparer.Ordinal).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private static string TicketCategory(TicketKind kind)
    {
        if (TicketKinds.IsEntrance(kind)) return "Entrance";
        return kind switch
        {
            TicketKind.Sleeping => "Sleeping",
            TicketKind.AleaMembership => "Membership",
            TicketKind.RichUncle or TicketKind.SecretUncle => "Donations",
            _ => "Other",
        };
    }
}
