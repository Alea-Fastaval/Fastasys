using Fastasys.Modules.AnnualCalendar.Contracts;
using Fastasys.Modules.AnnualCalendar.Domain;
using Fastasys.Modules.AnnualCalendar.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.AnnualCalendar.Entries;

internal sealed class CalendarEntries(AnnualCalendarDbContext db) : IAnnualCalendarEntries
{
    public Task<AnnualCalendarEntryDto[]> ListAsync(int? year, CancellationToken ct) =>
        Ordered(year).Select(entry => new AnnualCalendarEntryDto(entry.Id, entry.Year, entry.TitleDa, entry.TitleEn,
            entry.DescriptionDa, entry.DescriptionEn, entry.Category, entry.StartDate, entry.EndDate, entry.StartTime,
            entry.IsPublic, entry.Stamp)).ToArrayAsync(ct);

    public Task<PublicAnnualCalendarEntry[]> ListPublishedAsync(int? year, CancellationToken ct) =>
        Ordered(year).Where(entry => entry.IsPublic)
            .Select(entry => new PublicAnnualCalendarEntry(entry.Id, entry.TitleDa, entry.TitleEn, entry.DescriptionDa,
                entry.DescriptionEn, entry.Category, entry.StartDate, entry.EndDate, entry.StartTime)).ToArrayAsync(ct);

    private IOrderedQueryable<AnnualCalendarEntry> Ordered(int? year) =>
        db.AnnualCalendarEntries.AsNoTracking().Where(entry => entry.Year == year)
            .OrderBy(entry => entry.StartDate).ThenBy(entry => entry.StartTime).ThenBy(entry => entry.Id);

    public async Task<CalendarWriteResult> SaveAsync(int? id, AnnualCalendarInput input, int? activeYear, bool canPublish, CancellationToken ct)
    {
        if (input.Year != activeYear) return new(CalendarWriteStatus.Conflict);
        if (!CalendarRules.IsValid(input.Year, input.TitleDa, input.StartDate, input.EndDate, input.Category))
            return new(CalendarWriteStatus.Invalid);
        var entry = id.HasValue
            ? await db.AnnualCalendarEntries.SingleOrDefaultAsync(row => row.Id == id && row.Year == input.Year, ct)
            : new AnnualCalendarEntry { Year = input.Year };
        if (entry is null) return new(CalendarWriteStatus.NotFound);
        if (id.HasValue && entry.Stamp != input.Stamp) return new(CalendarWriteStatus.Conflict);
        entry.TitleDa = input.TitleDa.Trim();
        entry.TitleEn = Clean(input.TitleEn);
        entry.DescriptionDa = Clean(input.DescriptionDa);
        entry.DescriptionEn = Clean(input.DescriptionEn);
        entry.Category = input.Category;
        entry.StartDate = input.StartDate;
        entry.EndDate = input.EndDate;
        entry.StartTime = input.StartTime;
        // Calendar CRUD does not grant publishing or unpublishing.
        if (canPublish) entry.IsPublic = input.IsPublic;
        entry.Stamp = Guid.NewGuid();
        if (!id.HasValue) db.AnnualCalendarEntries.Add(entry);
        if (!await TrySave(ct)) return new(CalendarWriteStatus.Conflict);
        return new(CalendarWriteStatus.Saved, new AnnualCalendarEntryDto(entry.Id, entry.Year, entry.TitleDa, entry.TitleEn,
            entry.DescriptionDa, entry.DescriptionEn, entry.Category, entry.StartDate, entry.EndDate, entry.StartTime,
            entry.IsPublic, entry.Stamp));
    }

    public async Task<CalendarWriteResult> DeleteAsync(int id, int? year, Guid stamp, CancellationToken ct)
    {
        var entry = await db.AnnualCalendarEntries.SingleOrDefaultAsync(row => row.Id == id && row.Year == year, ct);
        if (entry is null) return new(CalendarWriteStatus.NotFound);
        if (stamp != entry.Stamp) return new(CalendarWriteStatus.Conflict);
        db.AnnualCalendarEntries.Remove(entry);
        return new(await TrySave(ct) ? CalendarWriteStatus.Deleted : CalendarWriteStatus.Conflict);
    }

    private async Task<bool> TrySave(CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); return true; }
        catch (DbUpdateConcurrencyException) { return false; }
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
