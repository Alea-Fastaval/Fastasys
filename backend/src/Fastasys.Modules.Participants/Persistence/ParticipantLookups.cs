using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Fastasys.Modules.Participants.Persistence;

/// <summary>
/// A participant category (the previous system: brugerkategorier). The previous system has no screen for them; they are maintained in
/// the database. The list was given by the user on 2026-11-11.
/// </summary>
[Table("participant_categories")]
internal class ParticipantCategory
{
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

/// <summary>A country (the previous system: countries).</summary>
[Table("countries")]
internal class Country
{
    [Key]
    [MaxLength(2)]
    public string Code { get; set; } = string.Empty;

    public string NameDanish { get; set; } = string.Empty;

    public string NameEnglish { get; set; } = string.Empty;
}
