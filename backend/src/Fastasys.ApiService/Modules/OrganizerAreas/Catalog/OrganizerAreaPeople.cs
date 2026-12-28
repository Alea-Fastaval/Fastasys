using Fastasys.ApiService.Data;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.OrganizerAreas.Catalog;

internal sealed class OrganizerAreaPeople(FastasysDbContext db) : IOrganizerAreaPeople
{
    public async Task<IReadOnlyDictionary<int, AreaPerson>> FindAsync(int[] ids, int[] existingIds, CancellationToken ct) =>
        await db.Users.Where(user => ids.Contains(user.Id) && (user.IsActive || existingIds.Contains(user.Id)))
            .Select(user => new AreaPerson(user.Id, user.Username, user.FirstName, user.LastName))
            .ToDictionaryAsync(user => user.Id, ct);
}
