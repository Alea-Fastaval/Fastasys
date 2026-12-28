using Fastasys.ApiService.Modules.Tickets.Contracts;

namespace Fastasys.ApiService.Modules.Tickets.Catalog;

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

public enum TicketCatalogStatus { Ok, Created, Deleted, Missing, Invalid, Conflict }
public record TicketCatalogResult(TicketCatalogStatus Status, TicketTypeDto? Value = null, object? Error = null);

public interface ITicketCatalogOperations
{
    Task<IReadOnlyList<TicketTypeDto>> GetAllAsync(CancellationToken ct);
    Task<TicketCatalogResult> GetAsync(int id, CancellationToken ct);
    Task<IReadOnlyList<TicketStatsGroupDto>> GetStatsAsync(CancellationToken ct);
    Task<TicketCatalogResult> CreateAsync(CreateTicketTypeDto dto, DateOnly? start, DateOnly? end, CancellationToken ct);
    Task<TicketCatalogResult> UpdateAsync(int id, UpdateTicketTypeDto dto, DateOnly? start, DateOnly? end, CancellationToken ct);
    Task<TicketCatalogResult> DeleteAsync(int id, CancellationToken ct);
}
