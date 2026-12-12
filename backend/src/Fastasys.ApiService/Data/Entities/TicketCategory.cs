using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Fastasys.ApiService.Data.Entities;

/// <summary>A staff-defined classification. It does not define a signup rule.</summary>
[Table("ticket_categories")]
public class TicketCategory
{
    public const int MaxNameLength = 64;

    public int Id { get; set; }

    [MaxLength(MaxNameLength)]
    public string NameDa { get; set; } = "";

    [MaxLength(MaxNameLength)]
    public string NameEn { get; set; } = "";

    public bool IsArchived { get; set; }
}
