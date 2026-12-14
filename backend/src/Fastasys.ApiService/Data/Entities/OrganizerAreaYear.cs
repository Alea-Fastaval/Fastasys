using System.ComponentModel.DataAnnotations.Schema;

namespace Fastasys.ApiService.Data.Entities;

[Table("organizer_area_years")]
public class OrganizerAreaYear
{
    public int AreaId { get; set; }
    public int Year { get; set; }
    public int? HagUserId { get; set; }
    public int? LeadUserId { get; set; }
    public string? HagName { get; set; }
    public string? LeadName { get; set; }
    public string? Notes { get; set; }
    public bool BudgetSubmitted { get; set; }
}
