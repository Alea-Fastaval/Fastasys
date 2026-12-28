using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Tickets.Catalog;
using Fastasys.Modules.Tickets.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Modules.Tickets.Categories;

internal sealed class TicketCategoryOperations(TicketsDbContext db) : ITicketCategoryOperations
{
    public async Task<IReadOnlyList<TicketCategoryDto>> GetAllAsync(CancellationToken ct) =>
        await db.TicketCategories.AsNoTracking()
                .OrderBy(x => x.NameDa)
                .ThenBy(x => x.Id)
                .Select(x => new TicketCategoryDto(
                    x.Id, x.NameDa, x.NameEn, x.IsArchived, db.TicketTypes.Count(t => t.TicketCategoryId == x.Id)
                ))
                .ToListAsync(ct);

    public async Task<TicketCategoryResult> CreateAsync(TicketCategoryFieldsDto dto, CancellationToken ct)
    {
        if (!ValidNames(dto, out var da, out var en))
            return new(TicketCatalogStatus.Invalid, Error: new { reason = "invalidNames" });

        var category = new TicketCategory { NameDa = da, NameEn = en };
        db.TicketCategories.Add(category);
        await db.SaveChangesAsync(ct);
        return new(TicketCatalogStatus.Created, ToDto(category, 0));
    }

    public async Task<TicketCategoryResult> UpdateAsync(int id, TicketCategoryFieldsDto dto, CancellationToken ct)
    {
        if (!ValidNames(dto, out var da, out var en))
            return new(TicketCatalogStatus.Invalid, Error: new { reason = "invalidNames" });

        var category = await db.TicketCategories.FindAsync([id], ct);
        if (category is null)
            return new(TicketCatalogStatus.Missing);

        category.NameDa = da;
        category.NameEn = en;
        category.IsArchived = dto.IsArchived;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(TicketCatalogStatus.Conflict, Error: new { reason = "changed" });
        }
        return new(TicketCatalogStatus.Ok, ToDto(category, await db.TicketTypes.CountAsync(x => x.TicketCategoryId == id, ct)));
    }

    public async Task<TicketCategoryResult> ArchiveAsync(int id, CancellationToken ct)
    {
        var category = await db.TicketCategories.FindAsync([id], ct);
        if (category is null)
            return new(TicketCatalogStatus.Missing);

        category.IsArchived = true;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(TicketCatalogStatus.Conflict, Error: new { reason = "changed" });
        }
        return new(TicketCatalogStatus.Ok, ToDto(category, await db.TicketTypes.CountAsync(x => x.TicketCategoryId == id, ct)));
    }

    public async Task<TicketCategoryResult> DeleteAsync(int id, CancellationToken ct)
    {
        var category = await db.TicketCategories.FindAsync([id], ct);
        if (category is null)
            return new(TicketCatalogStatus.Missing);

        var count = await db.TicketTypes.CountAsync(x => x.TicketCategoryId == id, ct);
        if (count > 0)
            return InUse(count);

        db.TicketCategories.Remove(category);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(TicketCatalogStatus.Missing);
        }
        catch (DbUpdateException e)
            when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation or "23001" })
        {
            // PostgreSQL 18 reports RESTRICT as 23001. Never cascade on a concurrent assignment.
            return InUse(await db.TicketTypes.CountAsync(x => x.TicketCategoryId == id, ct));
        }

        return new(TicketCatalogStatus.Deleted);
    }

    private static TicketCategoryResult InUse(int count) => new(TicketCatalogStatus.Conflict, Error: new { reason = "inUse", ticketCount = count });

    private static bool ValidNames(TicketCategoryFieldsDto dto, out string da, out string en)
    {
        da = dto.NameDa?.Trim() ?? "";
        en = dto.NameEn?.Trim() ?? "";
        return da.Length is > 0 and <= TicketCategory.MaxNameLength
            && en.Length is > 0 and <= TicketCategory.MaxNameLength;
    }

    private static TicketCategoryDto ToDto(TicketCategory x, int count) =>
        new(x.Id, x.NameDa, x.NameEn, x.IsArchived, count);
}
