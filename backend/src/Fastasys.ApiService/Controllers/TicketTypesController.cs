using System.Security.Claims;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Controllers;

// A ticket type (the previous system indgang) with the number of participants who have it (the previous system "Antal solgt"), not counting
// annulled participants (see SoldTickets)
public record TicketTypeDto(
    int Id,
    string Name,
    int Price,
    DateOnly Day,
    TicketKind Kind,
    bool IsAllConvention,
    TicketAgeGroup AgeGroup,
    bool IsForAleaMembers,
    bool IsForOrganizers,
    bool IsFastaFamily,
    bool IsOfferedInSignup,
    int SoldCount,
    int? TicketCategoryId = null
);

// The fields of the previous system create/edit form (indgang/createentry, indgang/editentry): Type, Pris and Start ("Dag"
// here), plus the fields that say what the type is (agreed 2026-11-24 and 2026-12-06, replacing the previous system's words in the
// name). Fields a kind doesn't use are stored as their defaults (see TicketTypesController.Apply).
public abstract record TicketTypeFieldsDto
{
    public string? Name { get; init; }
    public int? Price { get; init; }
    public DateOnly? Day { get; init; }
    public TicketKind? Kind { get; init; }
    private readonly int? ticketCategoryId;
    public int? TicketCategoryId
    {
        get => ticketCategoryId;
        init
        {
            ticketCategoryId = value;
            CategorySpecified = true;
        }
    }

    internal bool CategorySpecified { get; private init; }
    public bool IsAllConvention { get; init; }

    // Not sent: All
    public TicketAgeGroup? AgeGroup { get; init; }
    public bool IsForAleaMembers { get; init; }
    public bool IsForOrganizers { get; init; }
    public bool IsFastaFamily { get; init; }

    // Not sent: offered, like a new type in the form
    public bool IsOfferedInSignup { get; init; } = true;
}

public record CreateTicketTypeDto : TicketTypeFieldsDto;

public record UpdateTicketTypeDto : TicketTypeFieldsDto;

// One heading of the previous system statistics page (entry/stats): the ticket types with the same name, with the number of
// participants who have each. The heading is the name, with the kind of the first type under it (agreed 2026-11-25;
// The previous system's heading was only the kind, Indgang::getProperType, so different types looked the same).
public record TicketStatsGroupDto(
    string Name,
    TicketKind Kind,
    bool IsAllConvention,
    IReadOnlyList<TicketStatsTypeDto> Types
);

// One type under a heading: its day ("Ons, 24"), or "Partout", or nothing for a type without a day of its own
// (see TicketTypesController.HasOwnDay)
public record TicketStatsTypeDto(int Id, DateOnly Day, TicketKind Kind, bool IsAllConvention, int Count);

// The previous system EntranceController (the Indgang menu): all ticket types, one type, create, edit, delete and statistics.
// The previous system lets superuser and Infonaut use all of it; here entrance_view may look and entrance_edit may change.
[ApiController]
[Route("api/ticket-types")]
[Authorize(Policy = "TicketTypeView")]
public class TicketTypesController(
    FastasysDbContext db,
    IOptions<ConventionOptions> convention,
    ILogger<TicketTypesController> logger
) : ControllerBase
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
    [HttpGet]
    public async Task<ActionResult<IEnumerable<TicketTypeDto>>> GetAll()
    {
        var types = await db.TicketTypes.AsNoTracking().ToListAsync();
        var counts = await SoldCountsAsync();

        var sorted = types
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .ThenBy(t => t.Id)
            .Select(t => ToDto(t, counts))
            .ToList();

        return Ok(sorted);
    }

    // The previous system indgang/entry/:id:
    [HttpGet("{id:int}")]
    public async Task<ActionResult<TicketTypeDto>> Get(int id)
    {
        var type = await db.TicketTypes.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id);
        if (type == null)
            return NotFound(new { message = NotFoundMessage });

        var count = await SoldTickets().CountAsync(t => t.TicketTypeId == id);
        return Ok(ToDto(type, new Dictionary<int, int> { [id] = count }));
    }

    // The previous system entry/stats ("Statistik")
    [HttpGet("stats")]
    public async Task<ActionResult<IEnumerable<TicketStatsGroupDto>>> GetStats()
    {
        var types = await db.TicketTypes.AsNoTracking().OrderBy(t => t.Id).ToListAsync();
        var counts = await SoldCountsAsync();
        return Ok(ToStats(types, counts));
    }

    // The previous system indgang/createentry ("Opret indgangs-type")
    [HttpPost]
    [Authorize(Policy = "TicketTypeManagement")]
    public async Task<ActionResult<TicketTypeDto>> Create([FromBody] CreateTicketTypeDto dto)
    {
        var dates = await ConventionOptions.ReadEffectiveAsync(db, convention.Value, HttpContext?.RequestAborted ?? default);
        var (isValid, error) = Validate(dto, dates);
        if (!isValid)
            return BadRequest(new { message = error });

        await using var tx = db.Database.IsNpgsql() && dto.TicketCategoryId.HasValue
            ? await db.Database.BeginTransactionAsync(HttpContext?.RequestAborted ?? default)
            : null;
        if (!await CanAssignAsync(dto.TicketCategoryId, null))
            return Conflict(new { reason = "categoryUnavailable" });

        var type = new TicketType();
        Apply(type, dto, DayToStore(dto, dates)!.Value);

        db.TicketTypes.Add(type);
        await db.SaveChangesAsync();

        if (tx is not null)
            await tx.CommitAsync();

        logger.LogInformation("Ticket type {TicketTypeId} created by user {UserId}", type.Id, CurrentUserId());

        return CreatedAtAction(nameof(Get), new { id = type.Id }, ToDto(type, new Dictionary<int, int>()));
    }

    // The previous system indgang/editentry/:id: ("Opdater")
    [HttpPut("{id:int}")]
    [Authorize(Policy = "TicketTypeManagement")]
    public async Task<ActionResult<TicketTypeDto>> Update(int id, [FromBody] UpdateTicketTypeDto dto)
    {
        var type = await db.TicketTypes.FindAsync(id);
        if (type == null)
            return NotFound(new { message = NotFoundMessage });

        // A pre-category client updating other fields should not detach the existing category.
        if (!dto.CategorySpecified && dto.Kind == TicketKind.Other && type.TicketCategoryId is int existingCategory)
            dto = dto with { TicketCategoryId = existingCategory };

        var dates = await ConventionOptions.ReadEffectiveAsync(db, convention.Value, HttpContext?.RequestAborted ?? default);
        var (isValid, error) = Validate(dto, dates, type.Day);
        if (!isValid)
            return BadRequest(new { message = error });

        await using var tx = db.Database.IsNpgsql() && dto.TicketCategoryId.HasValue
            ? await db.Database.BeginTransactionAsync(HttpContext?.RequestAborted ?? default)
            : null;
        if (!await CanAssignAsync(dto.TicketCategoryId, type.TicketCategoryId))
            return Conflict(new { reason = "categoryUnavailable" });

        Apply(type, dto, DayToStore(dto, dates, type.Day)!.Value);
        await db.SaveChangesAsync();

        if (tx is not null)
            await tx.CommitAsync();

        logger.LogInformation("Ticket type {TicketTypeId} updated by user {UserId}", id, CurrentUserId());

        var count = await SoldTickets().CountAsync(t => t.TicketTypeId == id);
        return Ok(ToDto(type, new Dictionary<int, int> { [id] = count }));
    }

    // The previous system indgang/deleteentry/:id:. The previous system's foreign key from deltagere_indgang refuses to delete a type that
    // participants have, which showed an error page; it is refused with a reason instead (agreed 2026-11-24).
    [HttpDelete("{id:int}")]
    [Authorize(Policy = "TicketTypeManagement")]
    public async Task<IActionResult> Delete(int id)
    {
        var type = await db.TicketTypes.FindAsync(id);
        if (type == null)
            return NotFound(new { message = NotFoundMessage });

        if (await db.ParticipantTickets.AnyAsync(t => t.TicketTypeId == id))
            return Conflict(InUse);

        db.TicketTypes.Remove(type);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // A participant got the type at the same time (the foreign key is RESTRICT)
            return Conflict(InUse);
        }

        logger.LogInformation("Ticket type {TicketTypeId} deleted by user {UserId}", id, CurrentUserId());

        return Ok(new { message = "Ticket type deleted successfully" });
    }

    private async Task<bool> CanAssignAsync(int? requested, int? current)
    {
        if (requested is not int id || requested == current)
            return true;

        var ct = HttpContext?.RequestAborted ?? default;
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

    // Whether a type is for one day of its own, picked in the form's "Dag". A partout type is for the whole convention,
    // and an Alea membership isn't for a day at all, so they get the convention's first day (agreed 2026-11-25).
    public static bool HasOwnDay(TicketKind kind, bool isAllConvention) =>
        !isAllConvention && kind != TicketKind.AleaMembership;

    // Returns whether the form fields are valid and, if not, why. Invalid input is expected, so it never throws.
    // currentDay is the day of the type being updated.
    public static (bool IsValid, string Error) Validate(
        TicketTypeFieldsDto dto,
        ConventionOptions convention,
        DateOnly? currentDay = null
    )
    {
        // The previous system refuses a type that PHP's empty() calls empty, which includes "0"
        if (string.IsNullOrEmpty(dto.Name) || dto.Name == "0")
            return (false, "Type is required");
        if (dto.Name.Length > TicketType.MaxNameLength)
            return (false, $"Type can be at most {TicketType.MaxNameLength} characters");

        // The previous system's create form takes digits only (ctype_digit): whole kroner, 0 or more. Its edit form took anything
        // and stored text or an empty price as 0; it is checked like create (fixed 2026-11-24).
        if (dto.Price is null or < 0)
            return (false, "Price must be a whole number of 0 or more");

        if (dto.Kind is not { } kind || !Enum.IsDefined(kind))
            return (false, "Unknown kind");

        if (dto.TicketCategoryId is { } categoryId && (categoryId <= 0 || kind != TicketKind.Other))
            return (false, "Custom categories are only available for other tickets");

        if (dto.AgeGroup is { } ageGroup && !Enum.IsDefined(ageGroup))
            return (false, "Unknown age group");

        // The previous system turned an empty or unreadable start into 1 January 1970 (fixed 2026-11-24)
        var hasOwnDay = HasOwnDay(kind, dto.IsAllConvention);
        if (DayToStore(dto, convention, currentDay) is not { } day)
        {
            return hasOwnDay ? (false, "Day is required") : (false, "The convention's first day is not configured");
        }

        // The day is picked from the convention's days (agreed 2026-11-25; the previous system's date picker only suggested them).
        // A type keeps a day outside them when it isn't changed. Without the dates in the configuration it can't be
        // checked.
        if (
            hasOwnDay
            && convention.Start is { } start
            && convention.End is { } end
            && (day < start || day > end)
            && day != currentDay
        )
        {
            return (false, "Day must be one of the convention's days");
        }

        return (true, string.Empty);
    }

    // The day to store. A type without a day of its own (partout, or an Alea membership; see HasOwnDay) gets the
    // convention's first day, whatever was sent, like the previous system's partout types had (agreed 2026-11-25; the form hides
    // "Dag" for it). Without that date in the configuration it keeps its day, or takes the one sent. null when there is
    // no day to store.
    public static DateOnly? DayToStore(
        TicketTypeFieldsDto dto,
        ConventionOptions convention,
        DateOnly? currentDay = null
    ) =>
        HasOwnDay(dto.Kind ?? TicketKind.Entrance, dto.IsAllConvention)
            ? dto.Day
            : convention.Start ?? currentDay ?? dto.Day;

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
    private IQueryable<ParticipantTicket> SoldTickets() => db.ParticipantTickets.Where(t => !t.Participant.IsAnnulled);

    // How many participants have each type
    private async Task<Dictionary<int, int>> SoldCountsAsync() =>
        await SoldTickets()
            .GroupBy(t => t.TicketTypeId)
            .Select(g => new { TicketTypeId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.TicketTypeId, g => g.Count);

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

    private string? CurrentUserId() => User?.FindFirstValue(ClaimTypes.NameIdentifier);
}
