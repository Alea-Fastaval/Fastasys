using Fastasys.Persistence;
using Fastasys.ApiService.Modules.Rooms.Contracts;
using Fastasys.Modules.Rooms.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Modules.Rooms.Catalog;

public enum RoomDeleteStatus { Deleted, NotFound, InUse }

public interface IRoomOperations
{
    Task<IReadOnlyList<RoomDto>> ListAsync(CancellationToken ct);
    Task<RoomDto?> GetAsync(int id, CancellationToken ct);
    Task<bool> ExistsAsync(int id, CancellationToken ct);
    Task<RoomDeleteStatus> DeleteAsync(int id, CancellationToken ct);
}

internal sealed class RoomOperations(RoomsDbContext db, IRoomLodgingWriteScope writeScope, RoomContextScope contexts, IRoomActivityProjection activityProjection) : IRoomOperations
{
    public async Task<IReadOnlyList<RoomDto>> ListAsync(CancellationToken ct)
    {
        var rooms = await db.Rooms.AsNoTracking().Include(room => room.Attributes).OrderBy(room => room.Id).ToListAsync(ct);
        var photoCounts = await RoomCatalogProjection.Photos(db).GroupBy(item => item.RoomId)
            .Select(group => new { RoomId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.RoomId, group => group.Count, ct);

        return rooms.Select(room => RoomCatalogProjection.ToDto(room, photoCounts.GetValueOrDefault(room.Id))).ToArray();
    }

    public async Task<RoomDto?> GetAsync(int id, CancellationToken ct)
    {
        var room = await db.Rooms.AsNoTracking().Include(item => item.Attributes).SingleOrDefaultAsync(item => item.Id == id, ct);
        if (room is null)
            return null;

        return RoomCatalogProjection.ToDto(room, await RoomCatalogProjection.Photos(db).CountAsync(item => item.RoomId == id, ct));
    }

    public Task<bool> ExistsAsync(int id, CancellationToken ct) => db.Rooms.AnyAsync(room => room.Id == id, ct);

    public async Task<RoomDeleteStatus> DeleteAsync(int id, CancellationToken ct)
    {
        await using var transaction = await writeScope.BeginAsync(ct);
        await using var db = await contexts.EnlistAsync(transaction, ct);
        var room = await db.Rooms.Include(item => item.Attributes).SingleOrDefaultAsync(item => item.Id == id, ct);
        if (room is null)
            return RoomDeleteStatus.NotFound;

        // Both actual bookings and meeting-room assignments must survive an attempted deletion.
        if (await activityProjection.IsReferencedAsync(id, ct))
            return RoomDeleteStatus.InUse;

        db.Rooms.Remove(room);
        try
        {
            await db.SaveChangesAsync(ct);
            if (transaction is not null)
                await transaction.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return RoomDeleteStatus.NotFound;
        }
        catch (DbUpdateException e)
            when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation or "23001" })
        {
            // The database also protects bookings added between the check and the write.
            return RoomDeleteStatus.InUse;
        }

        return RoomDeleteStatus.Deleted;
    }
}
