using Fastasys.ApiService.Modules.Outlets;

namespace Fastasys.ApiService.Modules.Outlets.Contracts;

public record OutletActor(int Id, bool IsAdmin, bool HasModuleGrant);
public record OutletUserIdentity(int Id, string Username, string FirstName, string LastName, bool IsActive);

public interface IOutletUsers
{
    Task<bool> IsActiveAsync(int id, CancellationToken ct);
    Task<IReadOnlyList<OutletUserIdentity>> ReadAsync(int[] ids, bool candidates, CancellationToken ct);
}

public enum OutletStatus { Ok, Forbidden, NotFound, Invalid, Conflict, NoContent }
public record OutletResult<T>(OutletStatus Status, T? Value = default, string? Code = null);

public interface IOutletOperations
{
    Task<OutletResult<IReadOnlyList<SalesOutletDto>>> ListAsync(OutletActor actor, CancellationToken ct);
    Task<OutletResult<SalesOutletDto>> GetAsync(OutletActor actor, int id, CancellationToken ct);
    Task<OutletResult<SalesOutletDto>> CreateAsync(OutletActor actor, SalesOutletValues values, CancellationToken ct);
    Task<OutletResult<SalesOutletDto>> UpdateAsync(OutletActor actor, int id, SalesOutletValues values, CancellationToken ct);
    Task<OutletResult<IReadOnlyList<SalesOutletProductDto>>> ProductsAsync(OutletActor actor, int id, bool includeArchived, CancellationToken ct);
    Task<OutletResult<SalesOutletProductDto>> CreateProductAsync(OutletActor actor, int id, CreateSalesOutletProduct values, CancellationToken ct);
    Task<OutletResult<SalesOutletProductDto>> UpdateProductAsync(OutletActor actor, int id, int productId, UpdateSalesOutletProduct values, CancellationToken ct);
    Task<OutletResult<object>> ArchiveProductAsync(OutletActor actor, int id, int productId, CancellationToken ct);
    Task<OutletResult<IReadOnlyList<SalesOutletMemberDto>>> MembersAsync(OutletActor actor, int id, CancellationToken ct);
    Task<OutletResult<IReadOnlyList<SalesOutletCandidateDto>>> MemberCandidatesAsync(OutletActor actor, int id, CancellationToken ct);
    Task<OutletResult<SalesOutletMemberDto>> SetMemberAsync(OutletActor actor, int id, int userId, SalesOutletMemberValues values, CancellationToken ct);
    Task<OutletResult<object>> RemoveMemberAsync(OutletActor actor, int id, int userId, CancellationToken ct);
}
