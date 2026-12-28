using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
using Fastasys.ApiService.Data.Entities;

namespace Fastasys.ApiService.Data.Seed;

// The participant categories and organizer areas the user gave on 2026-11-11.
public static class ParticipantLookupSeed
{
    // Only Arrangør is an organizer category, as in the previous system after migration 1035
    public static readonly ParticipantCategory[] Categories = ParticipantCategorySeed.Rows
        .Select(row => new ParticipantCategory { Id = row.Id, Name = row.Name, IsOrganizer = row.IsOrganizer }).ToArray();

    public static readonly OrganizerArea[] OrganizerAreas = OrganizerAreaSeed.Rows
        .Select(row => new OrganizerArea { Id = row.Id, NameDanish = row.NameDanish }).ToArray();
}
