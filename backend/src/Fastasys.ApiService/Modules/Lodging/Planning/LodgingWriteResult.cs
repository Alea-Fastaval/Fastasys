using Fastasys.ApiService.Modules.Lodging.Contracts;

namespace Fastasys.ApiService.Modules.Lodging.Planning;

public enum LodgingWriteStatus { Saved, Invalid, Conflict }

public sealed record LodgingWriteResult(LodgingWriteStatus Status, LodgingSnapshot? Snapshot = null, string? Code = null,
    LodgingAssignmentDto? Assignment = null, LodgingConflict[]? Conflicts = null);
