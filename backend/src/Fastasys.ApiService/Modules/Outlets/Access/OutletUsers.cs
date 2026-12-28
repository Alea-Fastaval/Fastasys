using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Outlets.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Outlets.Access;

internal sealed class OutletUsers(FastasysDbContext db) : IOutletUsers
{
    public Task<bool> IsActiveAsync(int id, CancellationToken ct) =>
        db.Users.AnyAsync(user => user.Id == id && user.IsActive, ct);

    public async Task<IReadOnlyList<OutletUserIdentity>> ReadAsync(int[] ids, bool candidates, CancellationToken ct) =>
        await db.Users.AsNoTracking()
            .Where(user => candidates ? user.IsActive && !ids.Contains(user.Id) : ids.Contains(user.Id))
            .OrderBy(user => user.Username)
            .Select(user => new OutletUserIdentity(user.Id, user.Username, user.FirstName, user.LastName, user.IsActive))
            .ToListAsync(ct);
}
