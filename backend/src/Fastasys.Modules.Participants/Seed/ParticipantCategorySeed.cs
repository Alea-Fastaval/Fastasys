using Fastasys.ApiService.Modules.Participants.Contracts;

namespace Fastasys.ApiService.Data.Seed;

public sealed record ParticipantCategorySeedRow(int Id, string Name, bool IsOrganizer = false);

public static class ParticipantCategorySeed
{
    public static readonly ParticipantCategorySeedRow[] Rows =
    [
        new(ParticipantCategoryIds.Participant, "Deltager"),
        new(ParticipantCategoryIds.Organizer, "Arrangør", true),
        new(ParticipantCategoryIds.Junior, "Junior"),
        new(ParticipantCategoryIds.Parent, "Forældre"),
        new(5, "Freeloader"),
    ];
}
