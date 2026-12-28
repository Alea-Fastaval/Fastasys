namespace Fastasys.ApiService.Modules.OrganizerAreas.Catalog;

public enum AreaCatalogStatus { Created, Updated, Removed, NotFound, BadRequest, Conflict }
public record AreaCatalogResult(AreaCatalogStatus Status, object? Area = null);
public record AreaPerson(int Id, string Username, string FirstName, string LastName);

public interface IOrganizerAreaPeople
{
    Task<IReadOnlyDictionary<int, AreaPerson>> FindAsync(int[] ids, int[] existingIds, CancellationToken ct);
}

public interface IOrganizerAreaCatalog
{
    Task<object> ListAsync(int year, CancellationToken ct);
    Task<AreaCatalogResult> SaveAsync(int? id, OrganizerAreaInput input, CancellationToken ct);
    Task<AreaCatalogStatus> RemoveAsync(int id, RemoveOrganizerAreaInput input, CancellationToken ct);
}
