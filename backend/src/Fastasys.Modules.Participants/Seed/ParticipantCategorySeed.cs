namespace Fastasys.ApiService.Data.Seed;

public sealed record ParticipantCategorySeedRow(int Id, string Name, bool IsOrganizer = false);

public static class ParticipantCategorySeed
{
    public static readonly ParticipantCategorySeedRow[] Rows =
    [
        new(1, "Deltager"),
        new(2, "Arrangør", true),
        new(3, "Junior"),
        new(4, "Forældre"),
        new(5, "Freeloader"),
    ];
}
