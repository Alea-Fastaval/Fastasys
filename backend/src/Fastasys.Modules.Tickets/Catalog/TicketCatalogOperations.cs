using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Modules.Tickets.Domain;
using Fastasys.Modules.Tickets.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Tickets.Catalog;

internal sealed class TicketCatalogOperations(TicketsDbContext db) : ITicketCatalogOperations
{
    private const string NotFoundMessage = "Ticket type not found";

    // The reason tells the page which message to show
    private static readonly object InUse = new
    {
        message = "Participants have the ticket type, so it can't be deleted",
        reason = "inUse",
    };

    // The previous system indgang/entrytypes ("Alle indgangs-typer"): sorted by name with strcmp (byte-wise, case-sensitive) and
    // ties in id order. Ordinal comparison gives the same order without depending on the database collation.
    public async Task<IReadOnlyList<TicketTypeDto>> GetAllAsync(CancellationToken ct)
    {
        var types = await db.TicketTypes.AsNoTracking().ToListAsync(ct);
        var counts = await SoldCountsAsync(ct);

        var sorted = types
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .ThenBy(t => t.Id)
            .Select(t => ToDto(t, counts))
            .ToList();

        return sorted;
    }

    // The previous system indgang/entry/:id:
    public async Task<TicketCatalogResult> GetAsync(int id, CancellationToken ct)
    {
        var type = await db.TicketTypes.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id, ct);
        if (type == null)
            return new(TicketCatalogStatus.Missing, Error: new { message = NotFoundMessage });

        var count = await SoldTickets().CountAsync(t => t.TicketTypeId == id, ct);
        return new(TicketCatalogStatus.Ok, ToDto(type, new Dictionary<int, int> { [id] = count }));
    }

    // The previous system entry/stats ("Statistik")
    public async Task<IReadOnlyList<TicketStatsGroupDto>> GetStatsAsync(CancellationToken ct)
    {
        var types = await db.TicketTypes.AsNoTracking().OrderBy(t => t.Id).ToListAsync(ct);
        var counts = await SoldCountsAsync(ct);
        return ToStats(types, counts);
    }

    // The previous system indgang/createentry ("Opret indgangs-type")
    public async Task<TicketCatalogResult> CreateAsync(CreateTicketTypeDto dto, DateOnly? start, DateOnly? end, CancellationToken ct)
    {
        var (isValid, error) = Validate(dto, start, end);
        if (!isValid)
            return new(TicketCatalogStatus.Invalid, Error: new { message = error });

        await using var tx = db.Database.IsNpgsql() && dto.TicketCategoryId.HasValue
            ? await db.Database.BeginTransactionAsync(ct)
            : null;
        if (!await CanAssignAsync(dto.TicketCategoryId, null, ct))
            return new(TicketCatalogStatus.Conflict, Error: new { reason = "categoryUnavailable" });

        var type = new TicketType();
        Apply(type, dto, DayToStore(dto, start)!.Value);

        db.TicketTypes.Add(type);
        await db.SaveChangesAsync(ct);

        if (tx is not null)
            await tx.CommitAsync(ct);


        return new(TicketCatalogStatus.Created, ToDto(type, new Dictionary<int, int>()));
    }

    // The previous system indgang/editentry/:id: ("Opdater")
    public async Task<TicketCatalogResult> UpdateAsync(int id, UpdateTicketTypeDto dto, DateOnly? start, DateOnly? end, CancellationToken ct)
    {
        var type = await db.TicketTypes.FindAsync([id], ct);
        if (type == null)
            return new(TicketCatalogStatus.Missing, Error: new { message = NotFoundMessage });

        if (dto.Kind != type.Kind && (TicketKinds.IsJuniorAdmission(dto.Kind) || TicketKinds.IsJuniorAdmission(type.Kind))
            && await db.ParticipantTickets.AnyAsync(t => t.TicketTypeId == id, ct))
            return new(TicketCatalogStatus.Conflict, Error: new { reason = "juniorAdmissionManaged", message = "A sold Junior admission's kind cannot be changed." });

        // A pre-category client updating other fields should not detach the existing category.
        if (!dto.CategorySpecified && dto.Kind == TicketKind.Other && type.TicketCategoryId is int existingCategory)
            dto = dto with { TicketCategoryId = existingCategory };

        var (isValid, error) = Validate(dto, start, end, type.Day);
        if (!isValid)
            return new(TicketCatalogStatus.Invalid, Error: new { message = error });

        await using var tx = db.Database.IsNpgsql() && dto.TicketCategoryId.HasValue
            ? await db.Database.BeginTransactionAsync(ct)
            : null;
        if (!await CanAssignAsync(dto.TicketCategoryId, type.TicketCategoryId, ct))
            return new(TicketCatalogStatus.Conflict, Error: new { reason = "categoryUnavailable" });

        Apply(type, dto, DayToStore(dto, start, type.Day)!.Value);
        await db.SaveChangesAsync(ct);

        if (tx is not null)
            await tx.CommitAsync(ct);


        var count = await SoldTickets().CountAsync(t => t.TicketTypeId == id, ct);
        return new(TicketCatalogStatus.Ok, ToDto(type, new Dictionary<int, int> { [id] = count }));
    }

    // The previous system indgang/deleteentry/:id:. The previous system's foreign key from deltagere_indgang refuses to delete a type that
    // participants have, which showed an error page; it is refused with a reason instead (agreed 2026-11-24).
    public async Task<TicketCatalogResult> DeleteAsync(int id, CancellationToken ct)
    {
        var type = await db.TicketTypes.FindAsync([id], ct);
        if (type == null)
            return new(TicketCatalogStatus.Missing, Error: new { message = NotFoundMessage });

        if (await db.ParticipantTickets.AnyAsync(t => t.TicketTypeId == id, ct))
            return new(TicketCatalogStatus.Conflict, Error: InUse);

        db.TicketTypes.Remove(type);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // A participant got the type at the same time (the foreign key is RESTRICT)
            return new(TicketCatalogStatus.Conflict, Error: InUse);
        }


        return new(TicketCatalogStatus.Deleted);
    }

    private async Task<bool> CanAssignAsync(int? requested, int? current, CancellationToken ct)
    {
        if (requested is not int id || requested == current)
            return true;

        if (!db.Database.IsNpgsql())
            return await db.TicketCategories.AnyAsync(x => x.Id == id && !x.IsArchived, ct);

        // Hold a share lock until the ticket is saved so archive/delete and assignment cannot cross.
        var categories = await db.TicketCategories.FromSql(
            $"SELECT * FROM ticket_categories WHERE \"Id\" = {id} AND NOT \"IsArchived\" FOR SHARE"
        ).AsNoTracking().ToListAsync(ct);
        return categories.Count == 1;
    }

    // The previous system EntranceModel::getEntryStats and entrystats.phtml: the types grouped by name, the headings in the order
    // their name first appears (id order). Every type is listed, in id order. The previous system keyed the types by name and start
    // ($return[$type][$start] = $entry), so a later type with the same name and start hid the earlier one and its
    // count; every partout type now has the same day, so that would hide types (fixed 2026-11-25).
    public static IReadOnlyList<TicketStatsGroupDto> ToStats(
        IReadOnlyList<TicketType> typesInIdOrder,
        IReadOnlyDictionary<int, int> soldCounts
    ) =>
        typesInIdOrder
            .GroupBy(t => t.Name, StringComparer.Ordinal)
            .Select(group =>
            {
                var first = group.First();
                return new TicketStatsGroupDto(
                    group.Key,
                    first.Kind,
                    first.IsAllConvention,
                    group
                        .Select(t => new TicketStatsTypeDto(
                            t.Id,
                            t.Day,
                            t.Kind,
                            t.IsAllConvention,
                            soldCounts.GetValueOrDefault(t.Id)
                        ))
                        .ToList()
                );
            })
            .ToList();

    // Existing HTTP DTO and convention configuration are mapped into the pure ticket policy.
    public static bool HasOwnDay(TicketKind kind, bool isAllConvention) => TicketTypeRules.HasOwnDay(kind, isAllConvention);

    private static TicketTypeDraft Draft(TicketTypeFieldsDto dto) => new(dto.Name, dto.Price, dto.Day, dto.Kind,
        dto.TicketCategoryId, dto.IsAllConvention, dto.AgeGroup);

    public static (bool IsValid, string Error) Validate(TicketTypeFieldsDto dto, DateOnly? start, DateOnly? end, DateOnly? currentDay = null)
        => TicketTypeRules.Validate(Draft(dto), start, end, currentDay);

    public static DateOnly? DayToStore(TicketTypeFieldsDto dto, DateOnly? start, DateOnly? currentDay = null)
        => TicketTypeRules.DayToStore(Draft(dto), start, currentDay);

    // Stores the fields. The age group and the Alea/organizer ticks are only kept for entrance and sleep tickets, and
    // FastaFamily only for sleep tickets (the form hides them for other kinds), so a type changed to another kind
    // doesn't keep ticks nobody can see.
    public static void Apply(TicketType type, TicketTypeFieldsDto dto, DateOnly day)
    {
        var kind = dto.Kind!.Value;
        var hasAudience = TicketKinds.HasAudience(kind);

        type.Name = dto.Name!;
        type.Price = dto.Price!.Value;
        type.Day = day;
        type.Kind = kind;
        type.TicketCategoryId = dto.TicketCategoryId;
        type.IsAllConvention = dto.IsAllConvention;
        type.AgeGroup = hasAudience ? dto.AgeGroup ?? TicketAgeGroup.All : TicketAgeGroup.All;
        type.IsForAleaMembers = hasAudience && dto.IsForAleaMembers;
        type.IsForOrganizers = hasAudience && dto.IsForOrganizers;
        type.IsFastaFamily = kind == TicketKind.Sleeping && dto.IsFastaFamily;
        type.IsOfferedInSignup = dto.TicketCategoryId is null && dto.IsOfferedInSignup;
    }

    // The tickets "Antal solgt" and the statistics count (the previous system EntranceModel::getNumbersSold,
    // Indgang::getParticipantCount). The previous system counted the tickets of annulled participants too; they are left out
    // (agreed 2026-11-25). Their tickets still exist, so they still keep a type from being deleted.
    private IQueryable<TicketSaleReference> SoldTickets() => db.ParticipantTickets.Where(t => !t.Participant.IsAnnulled);

    // How many participants have each type
    private async Task<Dictionary<int, int>> SoldCountsAsync(CancellationToken ct) =>
        await SoldTickets()
            .GroupBy(t => t.TicketTypeId)
            .Select(g => new { TicketTypeId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.TicketTypeId, g => g.Count, ct);

    private static TicketTypeDto ToDto(TicketType t, IReadOnlyDictionary<int, int> soldCounts) =>
        new(
            t.Id,
            t.Name,
            t.Price,
            t.Day,
            t.Kind,
            t.IsAllConvention,
            t.AgeGroup,
            t.IsForAleaMembers,
            t.IsForOrganizers,
            t.IsFastaFamily,
            t.IsOfferedInSignup,
            soldCounts.GetValueOrDefault(t.Id),
            t.TicketCategoryId
        );
}
