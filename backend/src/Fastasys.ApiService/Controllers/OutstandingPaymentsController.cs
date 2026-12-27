using System.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Controllers;

public sealed record OutstandingPaymentRow(int Id, string Name, decimal SignupPrice, int AmountPaid, decimal Difference);
public sealed record OutstandingPaymentsReport(IReadOnlyList<OutstandingPaymentRow> Rows, decimal TotalDifference);

[ApiController]
[Route("api/accounting-overview/outstanding")]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class OutstandingPaymentsController(FastasysDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<OutstandingPaymentsReport>> Get(CancellationToken ct)
    {
        if (!AccountingAccess.CanView(User)) return Forbid();

        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct)
            : null;

        var participants = await db.Participants.AsNoTracking().Where(p => !p.IsAnnulled)
            .Select(p => new { p.Id, p.FirstName, p.LastName, p.Nickname, p.AmountPaid, p.FinancialSupport }).ToListAsync(ct);
        var prices = new Dictionary<int, decimal>();

        // The previous system's debtor list compares SignupTotal against all recorded payments, not the
        // earlier confirmed price, a provider attempt, or the real price at check-in.
        var tickets = await db.ParticipantTickets.AsNoTracking().Where(t => !t.Participant.IsAnnulled)
            .GroupBy(t => t.ParticipantId)
            .Select(g => new { Id = g.Key, Amount = g.Sum(t => (decimal)t.TicketType.Price) }).ToListAsync(ct);
        foreach (var row in tickets) Add(row.Id, row.Amount);

        var wear = await db.ParticipantWearOrders.AsNoTracking().Where(o => !o.Participant.IsAnnulled)
            .GroupBy(o => o.ParticipantId)
            .Select(g => new { Id = g.Key, Amount = g.Sum(o => (decimal)o.WearPrice.Price * o.Amount) }).ToListAsync(ct);
        foreach (var row in wear) Add(row.Id, row.Amount);

        var activities = await db.ScheduleSignups.AsNoTracking()
            .Where(s => !s.Participant.IsAnnulled && s.Role == RunSeatRole.Player && s.Schedule.CancelledAt == null)
            .GroupBy(s => s.ParticipantId)
            .Select(g => new { Id = g.Key, Amount = g.Sum(s => (decimal)s.Schedule.Activity.Price) }).ToListAsync(ct);
        foreach (var row in activities) Add(row.Id, row.Amount);

        var foodOrders = await db.ParticipantFoods.AsNoTracking().Where(o => !o.Participant.IsAnnulled)
            .Select(o => new
            {
                o.ParticipantId,
                Food = new FoodOrder(o.Date, o.FoodTypeId, o.FoodType.Price, o.FoodType.MealPeriod, o.Quantity),
            }).ToListAsync(ct);
        var support = participants.Where(p => p.FinancialSupport).Select(p => p.Id).ToHashSet();
        foreach (var group in foodOrders.GroupBy(o => o.ParticipantId))
            Add(group.Key, MealPriceRules.Food(group.Select(o => o.Food), support.Contains(group.Key)));

        var rows = participants.Select(p =>
            {
                var signupPrice = prices.GetValueOrDefault(p.Id);
                return new OutstandingPaymentRow(
                    p.Id, Participant.DisplayName(p.FirstName, p.LastName, p.Nickname),
                    signupPrice, p.AmountPaid, signupPrice - p.AmountPaid
                );
            })
            .Where(row => row.Difference > 0)
            .OrderByDescending(row => row.Difference).ThenBy(row => row.Id).ToArray();

        if (tx is not null) await tx.CommitAsync(ct);
        return new OutstandingPaymentsReport(rows, rows.Sum(r => r.Difference));

        void Add(int id, decimal amount) => prices[id] = prices.GetValueOrDefault(id) + amount;
    }
}
