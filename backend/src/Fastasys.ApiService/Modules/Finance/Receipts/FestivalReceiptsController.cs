using Fastasys.ApiService.Modules.Finance.Contracts;
using Fastasys.ApiService.Conventions;
using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Modules.Finance.Receipts;

[ApiController]
[Authorize]
[Route("api/economy/receipts/{year:int}")]
public class FestivalReceiptsController(FastasysDbContext db, IOptions<ConventionOptions> convention, TimeProvider clock, IOrganizerAreaFacts areaFacts, IFinanceReceipts receipts) : ControllerBase
{
    private const int MaxFile = IFinanceReceipts.MaxFile;
    internal const string Manage = "finance_receipt_manage";

    [HttpGet]
    public async Task<IActionResult> List([Range(2000, 2100)] int year, CancellationToken ct)
    {
        if (await Actor(ct) is null) return Forbid();
        return Ok(await receipts.ListAsync(year, ct));
    }

    [HttpGet("budget-lines")]
    public async Task<IActionResult> BudgetLines([Range(2000, 2100)] int year, CancellationToken ct)
    {
        if (await Actor(ct) is null) return Forbid();
        var names = (await areaFacts.ReadAsync(null, ct)).ToDictionary(area => area.Id, area => area.NameDanish);
        return Ok(await receipts.BudgetLinesAsync(year, names, ct));
    }

    [HttpPost]
    public Task<IActionResult> Create([Range(2000, 2100)] int year, ReceiptInput input, CancellationToken ct) =>
        Save(year, null, input, ct);

    [HttpPut("{id:int}")]
    public Task<IActionResult> Edit([Range(2000, 2100)] int year, int id, ReceiptInput input, CancellationToken ct) =>
        Save(year, id, input, ct);

    [HttpPost("{id:int}/attachment")]
    [RequestSizeLimit(MaxFile + 65536)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxFile + 65536)]
    public async Task<IActionResult> Attach([Range(2000, 2100)] int year, int id, [FromForm] Guid stamp, IFormFile file, CancellationToken ct)
    {
        if (await Actor(ct) is null) return Forbid();
        if (!await IsActiveYear(year, ct)) return Conflict();
        return Result(await receipts.AttachAsync(year, id, stamp, file.Length, file.CopyToAsync, ct));
    }

    [HttpGet("{id:int}/attachment")]
    public async Task<IActionResult> Download([Range(2000, 2100)] int year, int id, CancellationToken ct)
    {
        if (await Actor(ct) is null) return Forbid();
        var attachment = await receipts.DownloadAsync(year, id, ct);
        if (attachment is null) return NotFound();
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(attachment.Bytes, "application/octet-stream", attachment.Filename);
    }

    [HttpPost("{id:int}/actions")]
    public async Task<IActionResult> Change([Range(2000, 2100)] int year, int id, ReceiptAction input, CancellationToken ct)
    {
        var actor = await Actor(ct);
        if (actor is null) return Forbid();
        if (!await IsActiveYear(year, ct)) return Conflict();
        var now = clock.GetUtcNow();
        return Result(await receipts.ChangeAsync(year, id, actor.Value, input, ConventionTime.DateAt(now), now.UtcDateTime, ct));
    }

    private async Task<IActionResult> Save(int year, int? id, ReceiptInput input, CancellationToken ct)
    {
        var actor = await Actor(ct);
        if (actor is null) return Forbid();
        if (!await IsActiveYear(year, ct)) return Conflict();
        var now = clock.GetUtcNow();
        return Result(await receipts.SaveAsync(year, id, actor.Value, input, ConventionTime.DateAt(now), now.UtcDateTime, ct));
    }

    private IActionResult Result(FinanceResult result) => result.Status switch
    {
        FinanceStatus.Ok => Ok(result.Value),
        FinanceStatus.NotFound => NotFound(),
        FinanceStatus.Invalid => BadRequest(),
        _ => Conflict(),
    };

    private async Task<int?> Actor(CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return null;
        return await db.Users.AsNoTracking().AnyAsync(user => user.Id == id && user.IsActive &&
            user.UserRoles.Any(role => role.Role.Name == "Admin" || role.Role.RolePrivileges.Any(grant => grant.Privilege.Key == Manage)), ct)
            ? id : null;
    }

    private async Task<bool> IsActiveYear(int year, CancellationToken ct) =>
        (await ConventionOptions.ReadEffectiveAsync(db, convention.Value, ct)).Start?.Year == year;
}
