using System.Data.Common;

namespace Fastasys.ApiService.Modules.Activities.Contracts;

public sealed record RunSeatDraft(int RunId, int SeatNumber, int ParticipantId, RunSeatRole Role);
public sealed record RunSeatRoleChange(int RunId, int SeatNumber, int ParticipantId, RunSeatRole Role);
public sealed record RunSeatRemoval(int RunId, int SeatNumber, int ParticipantId);

public interface IActivityRunWrites
{
    Task<int> CreateAsync(int scheduleId, int roomId, DbTransaction? transaction, CancellationToken ct = default);
    Task UpdateRoomAsync(int id, int roomId, DbTransaction? transaction, CancellationToken ct = default);
    Task DeleteRunAsync(int id, bool removeParticipants, CancellationToken ct = default);
    Task ApplySeatsAsync(IReadOnlyCollection<RunSeatRemoval> removed, IReadOnlyCollection<RunSeatRoleChange> changed,
        IReadOnlyCollection<RunSeatDraft> added, DbTransaction? transaction, CancellationToken ct = default);
    Task<bool> RemoveSeatAsync(int runId, int participantId, CancellationToken ct = default);
    Task RemoveParticipantAsync(int participantId, DbTransaction? transaction, CancellationToken ct);
    Task ClearSeatsAsync(DbTransaction? transaction, CancellationToken ct);
}
