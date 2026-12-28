using System.ComponentModel.DataAnnotations;

namespace Fastasys.ApiService.Modules.OrganizerAreas.Catalog;

public record OrganizerAreaContactInput(int? UserId, [StringLength(150)] string? Name);

public record OrganizerAreaInput(
    [Required, StringLength(150)] string NameDanish,
    [StringLength(150)] string? NameEnglish,
    [StringLength(150)] string? Subcategory,
    [StringLength(254), EmailAddress] string? AreaEmail,
    [Required, MaxLength(25)] OrganizerAreaContactInput[] HagContacts,
    [Required, MaxLength(25)] OrganizerAreaContactInput[] AreaLeads,
    [StringLength(4000)] string? Notes,
    [Range(2000, 2100)] int Year,
    [MaxLength(25)] int[]? OrganizerUserIds = null
);

public record RemoveOrganizerAreaInput([Required, StringLength(150)] string Confirmation, [Range(2000, 2100)] int Year);
