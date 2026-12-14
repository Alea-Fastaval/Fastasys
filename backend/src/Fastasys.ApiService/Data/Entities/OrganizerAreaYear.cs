using System.ComponentModel.DataAnnotations.Schema;

namespace Fastasys.ApiService.Data.Entities;

[Table("organizer_area_years")]
public class OrganizerAreaYear
{
    public int AreaId { get; set; }
    public OrganizerArea Area { get; set; } = null!;
    public int Year { get; set; }
    public string? Notes { get; set; }
    public bool BudgetSubmitted { get; set; }
    public ICollection<OrganizerAreaAssignment> Contacts { get; set; } = new List<OrganizerAreaAssignment>();
}

[Table("organizer_area_assignments")]
public class OrganizerAreaAssignment
{
    public int Id { get; set; }
    public int AreaId { get; set; }
    public int Year { get; set; }
    public bool IsHagContact { get; set; }
    public bool IsOrganizer { get; set; }
    public int? UserId { get; set; }
    public string Name { get; set; } = string.Empty;
}
