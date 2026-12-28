namespace Fastasys.ApiService.Modules.Rooms.Contracts;

public enum RoomOperationStatus { Ok, NotFound, Invalid, Conflict }
public sealed record RoomOperationResult<T>(RoomOperationStatus Status, string? Error = null, T? Value = default);
