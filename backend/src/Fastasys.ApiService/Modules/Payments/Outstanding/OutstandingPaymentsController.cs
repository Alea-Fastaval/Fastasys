using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Modules.Payments.Contracts;
using System.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Payments.Outstanding;

public sealed record OutstandingPaymentRow(int Id, string Name, decimal SignupPrice, int AmountPaid, decimal Difference);
public sealed record OutstandingPaymentsReport(IReadOnlyList<OutstandingPaymentRow> Rows, decimal TotalDifference);

[ApiController]
[Route("api/accounting-overview/outstanding")]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class OutstandingPaymentsController(FastasysDbContext db, IPaymentPriceFacts priceFacts) : ControllerBase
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
        // Debtor list compares current signup price to recorded payments, not provider attempts or check-in price.
        var prices = await priceFacts.ReadActiveSignupPricesAsync(participants.Where(p => p.FinancialSupport).Select(p => p.Id).ToHashSet(), ct);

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
    }
}
