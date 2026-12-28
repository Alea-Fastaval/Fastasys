using System.ComponentModel.DataAnnotations.Schema;

namespace Fastasys.Modules.OrganizerAreas.Persistence;

[Table("organizer_area_years")]
internal sealed class OrganizerAreaYear
{
    public int AreaId { get; set; }
    public OrganizerArea Area { get; set; } = null!;
    public int Year { get; set; }
    public string? Notes { get; set; }
    public bool BudgetSubmitted { get; set; }
    public ICollection<OrganizerAreaAssignment> Contacts { get; set; } = new List<OrganizerAreaAssignment>();
}

[Table("organizer_area_assignments")]
internal sealed class OrganizerAreaAssignment
{
    public int Id { get; set; }
    public int AreaId { get; set; }
    public int Year { get; set; }
    public bool IsHagContact { get; set; }
    public bool IsOrganizer { get; set; }
    public int? UserId { get; set; }
    public string Name { get; set; } = string.Empty;
}

[Table("organizer_areas")]
internal sealed class OrganizerArea
{
    public int Id { get; set; }
    public string NameDanish { get; set; } = string.Empty;
    public string? NameEnglish { get; set; }
    public string? Subcategory { get; set; }
    public string? AreaEmail { get; set; }
    public bool IsArchived { get; set; }
}

internal sealed class AreaUser
{
    public int Id { get; set; }
}
