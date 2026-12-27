using System.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Controllers;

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
public sealed class AccountingOverviewController(FastasysDbContext db) : ControllerBase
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
        var tickets = await db.ParticipantTickets.AsNoTracking()
            .Where(t => !t.Participant.IsAnnulled)
            .GroupBy(t => new { t.TicketType.Kind, t.TicketType.Name, t.TicketType.Price })
            .Select(g => new { g.Key.Kind, g.Key.Name, g.Key.Price, Quantity = g.Count() }).ToListAsync(ct);
        charges.AddRange(tickets.Select(t => new AccountingLine(
            TicketCategory(t.Kind), t.Name, null, t.Quantity, (decimal)t.Price * t.Quantity
        )));

        var wear = await db.ParticipantWearOrders.AsNoTracking()
            .Where(o => !o.Participant.IsAnnulled)
            .GroupBy(o => new { o.WearPrice.WearType.NameDanish, o.WearPrice.WearType.NameEnglish, Category = o.WearPrice.ParticipantCategory.Name })
            .Select(g => new
            {
                g.Key.NameDanish,
                g.Key.NameEnglish,
                g.Key.Category,
                Quantity = g.Sum(o => o.Amount),
                Amount = g.Sum(o => (decimal)o.WearPrice.Price * o.Amount),
            }).ToListAsync(ct);
        charges.AddRange(wear.Select(row => new AccountingLine(
            "Wear", row.NameDanish + " · " + row.Category,
            string.IsNullOrWhiteSpace(row.NameEnglish) ? null : row.NameEnglish + " · " + row.Category,
            row.Quantity, row.Amount
        )));

        var foodOrders = await db.ParticipantFoods.AsNoTracking()
            .Where(o => !o.Participant.IsAnnulled)
            .Select(o => new FoodCharge(o.ParticipantId, o.Participant.FinancialSupport, o.FoodType.Name,
                o.FoodType.NameEnglish, new FoodOrder(
                    o.Date, o.FoodTypeId, o.FoodType.Price, o.FoodType.MealPeriod, o.Quantity
                )
            )).ToListAsync(ct);

        foreach (var group in foodOrders.GroupBy(order => order.ParticipantId))
        {
            var orders = group.ToArray();
            var net = MealPriceRules.FoodPrices(orders.Select(o => o.Order).ToArray(), orders[0].FinancialSupport).Prices;
            for (var i = 0; i < orders.Length; i++)
            {
                var row = orders[i];
                var gross = Math.Max(0, row.Order.Price) * row.Order.Quantity;
                charges.Add(new("Food", row.Name, row.NameEnglish, row.Order.Quantity, gross));
                if (gross > net[i])
                {
                    var discount = gross - net[i];
                    charges.Add(new("FoodSupport", row.Name, row.NameEnglish, (int)(discount / row.Order.Price), -discount));
                }
            }
        }

        // Match ParticipantPrices.CheckInTotal: assigned player spots, not signup wishes or hosts.
        var seats = await db.RunSeats.AsNoTracking()
            .Where(s => s.Role == RunSeatRole.Player && s.Run.Schedule.CancelledAt == null
                && !s.Participant.IsAnnulled && s.Run.Schedule.Activity.Price != 0)
            .GroupBy(s => new { s.Run.Schedule.Activity.Title, s.Run.Schedule.Activity.TitleEnglish, s.Run.Schedule.Activity.Price })
            .Select(g => new AccountingLine(
                "Activities", g.Key.Title, g.Key.TitleEnglish, g.Count(), (decimal)g.Key.Price * g.Count()
            )).ToListAsync(ct);
        charges.AddRange(seats);

        // A designer's automatic player spots are also charged by ParticipantSpots/ParticipantPrices.
        var designers = await db.Participants.CountAsync(
            p => !p.IsAnnulled && p.OrganizerAreaId == OrganizerArea.BoardGameDesignerId, ct);
        if (designers > 0)
        {
            var automatic = await db.Schedules.AsNoTracking()
                .Where(s => s.CancelledAt == null && s.Activity.AutoSignupCategory == AutoSignupCategory.Designer && s.Activity.Price != 0)
                .Select(s => new { s.Activity.Title, s.Activity.TitleEnglish, s.Activity.Price }).ToListAsync(ct);
            charges.AddRange(automatic.Select(s => new AccountingLine(
                "Activities", s.Title, s.TitleEnglish, designers, (decimal)s.Price * designers
            )));
        }

        // AmountPaid already includes any check-in settlement. Mock provider transactions are not receipts.
        var bookedPayments = await db.Participants
            .SumAsync(p => (decimal)p.AmountPaid, ct);

        // Outlet sales use the amount recorded on the sale, not today's product price. Do not mix with participant
        // collection: there is no ledger allocating receipts to booking items or reconciling the two sources.
        var sales = await db.Sales.AsNoTracking()
            .GroupBy(s => new { Outlet = s.Product.Outlet.Name, Product = s.Product.Name })
            .Select(g => new AccountingLine(g.Key.Outlet, g.Key.Product, null, g.Sum(s => s.Quantity), g.Sum(s => s.TotalAmount)))
            .ToListAsync(ct);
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

    private sealed record FoodCharge(int ParticipantId, bool FinancialSupport, string Name, string? NameEnglish, FoodOrder Order);
}
