using Fastasys.ApiService.Modules.Participants.Contracts;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Fastasys.ApiService.Data.Entities;

/// <summary>
/// A participant category (the previous system: brugerkategorier). The previous system has no screen for them; they are maintained in
/// the database. The list was given by the user on 2026-11-11.
/// </summary>
[Table("participant_categories")]
public class ParticipantCategory
{
    // The previous system code assumes 1 = Deltager and 2 = Arrangør; the ids are kept
    public const int ParticipantId = ParticipantCategoryIds.Participant;
    public const int OrganizerId = ParticipantCategoryIds.Organizer;

    // Junior. The previous system's signup counted its junior participants by category id 10; the seed gives Junior id 3.
    public const int JuniorId = ParticipantCategoryIds.Junior;

    // Forældre. The previous system's signup gave its parent category (id 11) the parent ticket.
    public const int ParentId = ParticipantCategoryIds.Parent;

    public int Id { get; set; }

    [MaxLength(256)]
    public string Name { get; set; } = string.Empty;

    // The previous system: arrangoer
    public bool IsOrganizer { get; set; }

    [MaxLength(512)]
    public string? Description { get; set; }

    // The category's ID card template (the previous system brugerkategorier_idtemplates); participants without their own template
    // get it
    public int? IdCardTemplateId { get; set; }
    public virtual IdCardTemplate? IdCardTemplate { get; set; }
}

/// <summary>
/// Read-only organizer area projection for legacy participant and finance navigation. OrganizerAreas owns writes.
/// </summary>
[Table("organizer_areas")]
public class OrganizerArea
{
    public int Id { get; set; }

    public string NameDanish { get; set; } = string.Empty;

    public string? NameEnglish { get; set; }

    public string? Subcategory { get; set; }

    public string? AreaEmail { get; set; }

    public bool IsArchived { get; set; }
}

/// <summary>A country (the previous system: countries).</summary>
[Table("countries")]
public class Country
{
    [Key]
    [MaxLength(2)]
    public string Code { get; set; } = string.Empty;

    public string NameDanish { get; set; } = string.Empty;

    public string NameEnglish { get; set; } = string.Empty;
}
