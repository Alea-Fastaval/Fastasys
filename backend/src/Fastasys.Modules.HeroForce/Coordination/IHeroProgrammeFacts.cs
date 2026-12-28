using Microsoft.EntityFrameworkCore.Storage;

namespace Fastasys.ApiService.Modules.HeroForce.Coordination;

public interface IHeroProgrammeFacts
{
    Task<IDbContextTransaction?> BeginAsync(CancellationToken ct);
    Task<bool> IsActiveAsync(int participantId, CancellationToken ct);
    Task<int> CountActiveAsync(int[] participantIds, CancellationToken ct);
    Task<int[]> ReadAttendingAsync(DateTime start, CancellationToken ct, int? participantId = null);
    Task<bool> HasOverlapAsync(int participantId, int shiftId, DateTime arrival, DateTime end, CancellationToken ct);
}
