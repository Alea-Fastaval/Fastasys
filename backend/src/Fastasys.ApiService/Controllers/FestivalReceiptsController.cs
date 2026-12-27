using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Fastasys.ApiService.Controllers;

public record ReceiptAllocationInput(int ScopeId, Guid BudgetLineId, decimal Amount);
public record ReceiptInput(
    Guid? Stamp,
    DateOnly Date,
    [Required, StringLength(200)] string Description,
    [Required, StringLength(150)] string Purchaser,
    [StringLength(1000)] string? Note,
    decimal Amount,
    bool IsPersonalExpense,
    [Required, MaxLength(50)] ReceiptAllocationInput[] Allocations
);
public record ReceiptAction(Guid Stamp, [Required, RegularExpression("^(post|void|reimburse)$")] string Action,
    [StringLength(1000)] string? Reason, DateOnly? PaymentDate);

[ApiController]
[Authorize]
[Route("api/economy/receipts/{year:int}")]
public class FestivalReceiptsController(FastasysDbContext db, IOptions<ConventionOptions> convention, TimeProvider clock, IOrganizerAreaFacts areaFacts) : ControllerBase
{
    private const int MaxFile = 5 * 1024 * 1024;
    internal const string Manage = "finance_receipt_manage";

    [HttpGet]
    public async Task<IActionResult> List([Range(2000, 2100)] int year, CancellationToken ct)
    {
        if (await Actor(ct) is null) return Forbid();
        var rows = await db.FestivalReceipts.AsNoTracking().Where(row => row.Year == year)
            .OrderByDescending(row => row.Id).Include(row => row.Allocations).ToListAsync(ct);
        var attachments = await db.FestivalReceiptAttachments.AsNoTracking()
            .Where(item => db.FestivalReceipts.Any(row => row.Id == item.ReceiptId && row.Year == year))
            .Select(item => new { item.ReceiptId, item.Extension }).ToDictionaryAsync(item => item.ReceiptId, item => item.Extension, ct);
        return Ok(rows.Select(row => Summary(row, attachments.GetValueOrDefault(row.Id))));
    }

    [HttpGet("budget-lines")]
    public async Task<IActionResult> BudgetLines([Range(2000, 2100)] int year, CancellationToken ct)
    {
        if (await Actor(ct) is null) return Forbid();
        var sources = await Sources(year, ct);
        var names = (await areaFacts.ReadAsync(null, ct)).ToDictionary(area => area.Id, area => area.NameDanish);
        return Ok(sources.OrderBy(item => item.Value.Line.Post).ThenBy(item => item.Value.Line.Title).Select(item => new
        {
            item.Key.ScopeId,
            item.Key.BudgetLineId,
            item.Value.Line.Post,
            item.Value.Line.Title,
            owner = names.GetValueOrDefault(item.Key.ScopeId),
        }));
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
        var row = await Find(year, id, ct);
        if (row is null) return NotFound();
        if (row.PostedAtUtc.HasValue || stamp != row.Stamp) return Conflict();
        if (file.Length is <= 0 or > MaxFile) return BadRequest();
        await using var stream = new MemoryStream((int)file.Length);
        await file.CopyToAsync(stream, ct);
        var bytes = stream.ToArray();
        var extension = Extension(bytes);
        if (extension is null) return BadRequest();
        var attachment = await db.FestivalReceiptAttachments.FindAsync([id], ct);
        if (attachment is null)
        {
            attachment = new FestivalReceiptAttachment { ReceiptId = id };
            db.FestivalReceiptAttachments.Add(attachment);
        }
        attachment.Bytes = bytes;
        attachment.Extension = extension;
        row.Stamp = Guid.NewGuid();
        return await Store(ct) ? Ok(Summary(row, extension)) : Conflict();
    }

    [HttpGet("{id:int}/attachment")]
    public async Task<IActionResult> Download([Range(2000, 2100)] int year, int id, CancellationToken ct)
    {
        if (await Actor(ct) is null) return Forbid();
        var attachment = await db.FestivalReceiptAttachments.AsNoTracking()
            .SingleOrDefaultAsync(item => item.ReceiptId == id &&
                db.FestivalReceipts.Any(row => row.Id == id && row.Year == year), ct);
        if (attachment is null) return NotFound();
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(attachment.Bytes, "application/octet-stream", $"{Reference(year, id)}.{attachment.Extension}");
    }

    [HttpPost("{id:int}/actions")]
    public async Task<IActionResult> Change([Range(2000, 2100)] int year, int id, ReceiptAction input, CancellationToken ct)
    {
        var actor = await Actor(ct);
        if (actor is null) return Forbid();
        if (!await IsActiveYear(year, ct)) return Conflict();
        var row = await Find(year, id, ct);
        if (row is null) return NotFound();
        if (row.Stamp != input.Stamp || row.VoidedAtUtc.HasValue) return Conflict();
        var extension = await AttachmentExtension(row.Id, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        switch (input.Action)
        {
            case "post" when row.PostedAtUtc is null:
                if (extension is null || row.Allocations.Sum(item => item.Amount) != row.Amount) return BadRequest();
                var sources = await Sources(year, ct);
                foreach (var item in row.Allocations)
                {
                    if (!sources.TryGetValue((item.ScopeId, item.BudgetLineId), out var source) || source.Version != item.BudgetVersion)
                        return Conflict();
                }
                row.PostedBy = actor;
                row.PostedAtUtc = now;
                break;
            case "void" when row.PostedAtUtc.HasValue && row.ReimbursedOn is null &&
                !string.IsNullOrWhiteSpace(input.Reason):
                row.VoidReason = input.Reason.Trim();
                row.VoidedBy = actor;
                row.VoidedAtUtc = now;
                break;
            case "reimburse" when row.PostedAtUtc.HasValue && row.IsPersonalExpense && row.ReimbursedOn is null &&
                input.PaymentDate is DateOnly date && date >= row.Date && date <= CopenhagenToday():
                row.ReimbursedOn = date;
                row.ReimbursementRecordedBy = actor;
                break;
            default:
                return Conflict();
        }
        row.Stamp = Guid.NewGuid();
        return await Store(ct) ? Ok(Summary(row, extension)) : Conflict();
    }

    private async Task<IActionResult> Save(int year, int? id, ReceiptInput input, CancellationToken ct)
    {
        var actor = await Actor(ct);
        if (actor is null) return Forbid();
        if (!await IsActiveYear(year, ct)) return Conflict();
        if (input.Date == default || input.Date > CopenhagenToday() || !Money(input.Amount) ||
            string.IsNullOrWhiteSpace(input.Description) || string.IsNullOrWhiteSpace(input.Purchaser) ||
            input.Allocations.Any(item => item is null || !Money(item.Amount)) ||
            input.Allocations.Sum(item => item.Amount) > input.Amount ||
            input.Allocations.Select(item => (item.ScopeId, item.BudgetLineId)).Distinct().Count() != input.Allocations.Length)
            return BadRequest();

        var row = id is int value ? await Find(year, value, ct) : new FestivalReceipt
        {
            Year = year,
            CreatedBy = actor.Value,
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
        };
        if (row is null) return NotFound();
        if (row.PostedAtUtc.HasValue || id.HasValue && row.Stamp != input.Stamp) return Conflict();
        var sources = await Sources(year, ct);
        var updated = new List<FestivalReceiptAllocation>();
        foreach (var item in input.Allocations)
        {
            if (!sources.TryGetValue((item.ScopeId, item.BudgetLineId), out var source)) return BadRequest();
            updated.Add(new FestivalReceiptAllocation
            {
                ScopeId = item.ScopeId,
                BudgetLineId = item.BudgetLineId,
                BudgetVersion = source.Version,
                Post = source.Line.Post,
                LineTitle = source.Line.Title,
                Amount = item.Amount,
            });
        }
        foreach (var previous in row.Allocations.ToArray())
        {
            var replacement = updated.SingleOrDefault(item => item.ScopeId == previous.ScopeId && item.BudgetLineId == previous.BudgetLineId);
            if (replacement is null) db.FestivalReceiptAllocations.Remove(previous);
            else
            {
                previous.BudgetVersion = replacement.BudgetVersion;
                previous.Post = replacement.Post;
                previous.LineTitle = replacement.LineTitle;
                previous.Amount = replacement.Amount;
                updated.Remove(replacement);
            }
        }
        foreach (var allocation in updated) row.Allocations.Add(allocation);
        row.Date = input.Date;
        row.Description = input.Description.Trim();
        row.Purchaser = input.Purchaser.Trim();
        row.Note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim();
        row.Amount = input.Amount;
        row.IsPersonalExpense = input.IsPersonalExpense;
        row.Stamp = Guid.NewGuid();
        if (!id.HasValue) db.FestivalReceipts.Add(row);
        return await Store(ct) ? Ok(Summary(row, await AttachmentExtension(row.Id, ct))) : Conflict();
    }

    private async Task<Dictionary<(int ScopeId, Guid BudgetLineId), (int Version, BudgetLine Line)>> Sources(int year, CancellationToken ct)
    {
        var budgets = await db.FestivalBudgets.AsNoTracking().Where(row => row.Year == year && row.ApprovedRevision > 0)
            .Include(row => row.Revisions.Where(item => item.Action == "approve" || item.Action == "correct")).ToListAsync(ct);
        return budgets.SelectMany(row => FestivalBudgetController.Approved(row).Where(line => line.Kind == "expense")
            .Select(line => (row.ScopeId, row.ApprovedRevision, Line: line)))
            .ToDictionary(item => (item.ScopeId, item.Line.Id), item => (item.ApprovedRevision, item.Line));
    }

    private async Task<int?> Actor(CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return null;
        return await db.Users.AsNoTracking().AnyAsync(user => user.Id == id && user.IsActive &&
            user.UserRoles.Any(role => role.Role.Name == "Admin" || role.Role.RolePrivileges.Any(grant => grant.Privilege.Key == Manage)), ct)
            ? id : null;
    }

    private Task<FestivalReceipt?> Find(int year, int id, CancellationToken ct) =>
        db.FestivalReceipts.Include(row => row.Allocations).SingleOrDefaultAsync(row => row.Year == year && row.Id == id, ct);
    private Task<string?> AttachmentExtension(int id, CancellationToken ct) =>
        db.FestivalReceiptAttachments.AsNoTracking().Where(item => item.ReceiptId == id).Select(item => item.Extension).SingleOrDefaultAsync(ct);
    private async Task<bool> IsActiveYear(int year, CancellationToken ct) =>
        (await ConventionOptions.ReadEffectiveAsync(db, convention.Value, ct)).Start?.Year == year;
    private DateOnly CopenhagenToday() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(clock.GetUtcNow(), "Europe/Copenhagen").DateTime);
    private static bool Money(decimal amount) => amount is > 0 and <= 1000000000 && decimal.Round(amount, 2) == amount;
    private static string Reference(int year, int id) => $"BIL-{year}-{id:D4}";

    private async Task<bool> Store(CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); return true; }
        catch (DbUpdateConcurrencyException) { return false; }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }) { return false; }
    }

    private static string? Extension(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith("%PDF-"u8)) return "pdf";
        if (bytes.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return "png";
        if (bytes.StartsWith(new byte[] { 255, 216, 255 })) return "jpg";
        return null;
    }

    private static object Summary(FestivalReceipt row, string? extension) => new
    {
        row.Id,
        Reference = Reference(row.Year, row.Id),
        row.Stamp,
        row.Date,
        row.Description,
        row.Purchaser,
        row.Note,
        row.Amount,
        row.IsPersonalExpense,
        row.PostedAtUtc,
        row.VoidedAtUtc,
        row.VoidReason,
        row.ReimbursedOn,
        Attachment = extension,
        Allocations = row.Allocations.Select(item => new { item.ScopeId, item.BudgetLineId, item.Post, item.LineTitle, item.Amount }),
    };
}
