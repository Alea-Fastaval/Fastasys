using Fastasys.ApiService.Modules.Tickets.Catalog;

namespace Fastasys.ApiService.Modules.Tickets.Categories;

public record TicketCategoryDto(int Id, string NameDa, string NameEn, bool IsArchived, int TicketCount);
public record TicketCategoryFieldsDto(string? NameDa, string? NameEn, bool IsArchived = false);

public record TicketCategoryResult(TicketCatalogStatus Status, TicketCategoryDto? Value = null, object? Error = null);

public interface ITicketCategoryOperations
{
    Task<IReadOnlyList<TicketCategoryDto>> GetAllAsync(CancellationToken ct);
    Task<TicketCategoryResult> CreateAsync(TicketCategoryFieldsDto dto, CancellationToken ct);
    Task<TicketCategoryResult> UpdateAsync(int id, TicketCategoryFieldsDto dto, CancellationToken ct);
    Task<TicketCategoryResult> ArchiveAsync(int id, CancellationToken ct);
    Task<TicketCategoryResult> DeleteAsync(int id, CancellationToken ct);
}
