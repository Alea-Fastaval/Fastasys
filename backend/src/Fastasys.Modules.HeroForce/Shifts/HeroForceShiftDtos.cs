namespace Fastasys.ApiService.Modules.HeroForce.Shifts;

public record HeroForceCategoryDto(int Id, string Name, string Description, string ColorHex);

public record HeroForceShiftDto(
    int Id,
    int CategoryId,
    string CategoryName,
    string Title,
    string Description,
    DateTime StartTime,
    DateTime EndTime,
    int MaxParticipants,
    int CurrentParticipants
);

public record CreateHeroForceShiftDto(
    int CategoryId,
    string Title,
    string Description,
    DateTime StartTime,
    DateTime EndTime,
    int MaxParticipants,
    string? MeetingPlace = null
);
