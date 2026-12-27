namespace Fastasys.ApiService.Modules.Lodging.Contracts;

public sealed record LodgingNight(DateOnly Date, string Room);
public sealed record LodgingRoom(int Id, string Name, string Location, int Capacity, string? RoomType, bool IsDefault);
public sealed record LodgingParticipant(int Id, string Name, int? Age, string? Notes, string? SignupNote,
    DateOnly[] RequestedNights, string[] PreferredRoomTypes, int? GroupId, bool IsAnnulled);
public sealed record LodgingAssignmentDto(int ParticipantId, DateOnly Date, int? RoomId, string State);
public sealed record LodgingConflict(int RoomId, DateOnly Date, int Capacity, int Assigned, int Over);
public sealed record LodgingSnapshot(DateOnly[] Nights, LodgingRoom[] Rooms, LodgingParticipant[] Participants,
    LodgingAssignmentDto[] Assignments, LodgingConflict[] Conflicts, DateOnly[] StatisticsNights);
