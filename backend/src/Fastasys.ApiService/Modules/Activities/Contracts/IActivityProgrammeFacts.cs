using System.Text.Json.Serialization;

namespace Fastasys.ApiService.Modules.Activities.Contracts;

// Aktivitet ("Title / TitleEnglish", linked to the activity), Tid ("Onsdag 10:00 -> Onsdag 14:00"), Prio and S / SL.
// Priority is shown as it is: 1-4 for players, and 0 (from the previous system signup) or 1 for game masters.
public record ParticipantActivitySignupDto(
    int ActivityId,
    string Title,
    string TitleEnglish,
    int ScheduleId,
    DateTime Start,
    DateTime End,
    int Priority,
    RunSeatRole Role);

// What the participant is on a row of the Aktiviteter box (the previous system pladser.type): "spiller", "spilleder", or
// "designer" for a designer's own game
[JsonConverter(typeof(JsonStringEnumConverter<ParticipantActivityRole>))]
public enum ParticipantActivityRole
{
    Player,
    GameMaster,
    Designer
}

// One row of the Aktiviteter box of the previous system participant page (visdeltager.phtml, .aktivitetboxen):
// Aktivitet (Title, linked to the activity), Tid ("Onsdag 10:00 -> Onsdag 14:00"), S / SL (Role), Hold (RunNumber,
// linked to the run) and Sted ("RoomName, RoomLocation").
// The rows of a board game designer's own game and of the activities with automatic signup have no run, so RunId and
// RunNumber are null and the room is the schedule's meeting room, which can be missing.
public record ParticipantActivityDto(
    int ActivityId,
    string Title,
    DateTime Start,
    DateTime End,
    ParticipantActivityRole Role,
    int? RunId,
    int? RunNumber,
    string? RoomName,
    string? RoomLocation);

public sealed record ParticipantSpotIdentity(int Id, int? OrganizerAreaId, int? GameActivityId);

public interface IActivityProgrammeFacts
{
    Task<IReadOnlyList<ParticipantActivityDto>> ReadActivitiesAsync(ParticipantSpotIdentity participant);
    Task<IReadOnlyList<ParticipantActivitySignupDto>> ReadWishesAsync(int participantId);
}
