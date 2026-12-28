using Fastasys.ApiService.Modules.Finance.Budgets;
using Fastasys.ApiService.Modules.Finance.Contracts;
using Fastasys.ApiService.Modules.Finance.Domain;
using Fastasys.Modules.Finance.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Finance.Receipts;

internal sealed class FinanceReceipts(FinanceDbContext db) : IFinanceReceipts
{
    public async Task<object> ListAsync(int year, CancellationToken ct)
    {
        var rows = await db.FestivalReceipts.AsNoTracking().Where(row => row.Year == year)
            .OrderByDescending(row => row.Id).Include(row => row.Allocations).ToListAsync(ct);
        var attachments = await db.FestivalReceiptAttachments.AsNoTracking()
            .Where(item => db.FestivalReceipts.Any(row => row.Id == item.ReceiptId && row.Year == year))
            .Select(item => new { item.ReceiptId, item.Extension }).ToDictionaryAsync(item => item.ReceiptId, item => item.Extension, ct);
        return rows.Select(row => Summary(row, attachments.GetValueOrDefault(row.Id))).ToArray();
    }

    public async Task<object> BudgetLinesAsync(int year, IReadOnlyDictionary<int, string> owners, CancellationToken ct)
    {
        var sources = await Sources(year, ct);
        return sources.OrderBy(item => item.Value.Line.Post).ThenBy(item => item.Value.Line.Title).Select(item => new
        {
            item.Key.ScopeId,
            item.Key.BudgetLineId,
            item.Value.Line.Post,
            item.Value.Line.Title,
            owner = owners.GetValueOrDefault(item.Key.ScopeId),
        }).ToArray();
    }

    public async Task<FinanceResult> AttachAsync(int year, int id, Guid stamp, long length, Func<Stream, CancellationToken, Task> copy, CancellationToken ct)
    {
        var row = await Find(year, id, ct);
        if (row is null) return new(FinanceStatus.NotFound);
        if (row.PostedAtUtc.HasValue || stamp != row.Stamp) return new(FinanceStatus.Conflict);
        if (length is <= 0 or > IFinanceReceipts.MaxFile) return new(FinanceStatus.Invalid);
        await using var stream = new MemoryStream((int)length);
        await copy(stream, ct);
        var bytes = stream.ToArray();
        var extension = ReceiptRules.Extension(bytes);
        if (extension is null) return new(FinanceStatus.Invalid);
        var attachment = await db.FestivalReceiptAttachments.FindAsync([id], ct);
        if (attachment is null)
        {
            attachment = new FestivalReceiptAttachment { ReceiptId = id };
            db.FestivalReceiptAttachments.Add(attachment);
        }
        attachment.Bytes = bytes;
        attachment.Extension = extension;
        row.Stamp = Guid.NewGuid();
        return await db.TrySaveOptimisticAsync(ct, uniqueViolationIsConflict: true) ? new(FinanceStatus.Ok, Summary(row, extension)) : new(FinanceStatus.Conflict);
    }

    public async Task<ReceiptAttachment?> DownloadAsync(int year, int id, CancellationToken ct)
    {
        var attachment = await db.FestivalReceiptAttachments.AsNoTracking()
            .SingleOrDefaultAsync(item => item.ReceiptId == id &&
                db.FestivalReceipts.Any(row => row.Id == id && row.Year == year), ct);
        return attachment is null ? null : new(attachment.Bytes, $"{Reference(year, id)}.{attachment.Extension}");
    }

    public async Task<FinanceResult> ChangeAsync(int year, int id, int actor, ReceiptAction input, DateOnly today, DateTime now, CancellationToken ct)
    {
        var row = await Find(year, id, ct);
        if (row is null) return new(FinanceStatus.NotFound);
        if (row.Stamp != input.Stamp || row.VoidedAtUtc.HasValue) return new(FinanceStatus.Conflict);
        var extension = await AttachmentExtension(row.Id, ct);
        switch (input.Action)
        {
            case "post" when row.PostedAtUtc is null:
                if (extension is null || row.Allocations.Sum(item => item.Amount) != row.Amount) return new(FinanceStatus.Invalid);
                var sources = await Sources(year, ct);
                foreach (var item in row.Allocations)
                {
                    if (!sources.TryGetValue((item.ScopeId, item.BudgetLineId), out var source) || source.Version != item.BudgetVersion)
                        return new(FinanceStatus.Conflict);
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
                input.PaymentDate is DateOnly date && date >= row.Date && date <= today:
                row.ReimbursedOn = date;
                row.ReimbursementRecordedBy = actor;
                break;
            default:
                return new(FinanceStatus.Conflict);
        }
        row.Stamp = Guid.NewGuid();
        return await db.TrySaveOptimisticAsync(ct, uniqueViolationIsConflict: true) ? new(FinanceStatus.Ok, Summary(row, extension)) : new(FinanceStatus.Conflict);
    }

    public async Task<FinanceResult> SaveAsync(int year, int? id, int actor, ReceiptInput input, DateOnly today, DateTime now, CancellationToken ct)
    {
        if (!ReceiptRules.IsValidDraft(input, today)) return new(FinanceStatus.Invalid);

        var row = id is int value ? await Find(year, value, ct) : new FestivalReceipt
        {
            Year = year,
            CreatedBy = actor,
            CreatedAtUtc = now,
        };
        if (row is null) return new(FinanceStatus.NotFound);
        if (row.PostedAtUtc.HasValue || id.HasValue && row.Stamp != input.Stamp) return new(FinanceStatus.Conflict);
        var sources = await Sources(year, ct);
        var updated = new List<FestivalReceiptAllocation>();
        foreach (var item in input.Allocations)
        {
            if (!sources.TryGetValue((item.ScopeId, item.BudgetLineId), out var source)) return new(FinanceStatus.Invalid);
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
        return await db.TrySaveOptimisticAsync(ct, uniqueViolationIsConflict: true) ? new(FinanceStatus.Ok, Summary(row, await AttachmentExtension(row.Id, ct))) : new(FinanceStatus.Conflict);
    }

    private async Task<Dictionary<(int ScopeId, Guid BudgetLineId), (int Version, BudgetLine Line)>> Sources(int year, CancellationToken ct)
    {
        var budgets = await db.FestivalBudgets.AsNoTracking().Where(row => row.Year == year && row.ApprovedRevision > 0)
            .Include(row => row.Revisions.Where(item => item.Action == "approve" || item.Action == "correct")).ToListAsync(ct);
        return budgets.SelectMany(row => BudgetSnapshots.Approved(row).Where(line => line.Kind == "expense")
            .Select(line => (row.ScopeId, row.ApprovedRevision, Line: line)))
            .ToDictionary(item => (item.ScopeId, item.Line.Id), item => (item.ApprovedRevision, item.Line));
    }

    private Task<FestivalReceipt?> Find(int year, int id, CancellationToken ct) =>
        db.FestivalReceipts.Include(row => row.Allocations).SingleOrDefaultAsync(row => row.Year == year && row.Id == id, ct);
    private Task<string?> AttachmentExtension(int id, CancellationToken ct) =>
        db.FestivalReceiptAttachments.AsNoTracking().Where(item => item.ReceiptId == id).Select(item => item.Extension).SingleOrDefaultAsync(ct);
    private static string Reference(int year, int id) => $"BIL-{year}-{id:D4}";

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
