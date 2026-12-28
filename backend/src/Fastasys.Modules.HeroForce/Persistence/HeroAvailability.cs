using Fastasys.ApiService.Modules.HeroForce.Contracts;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace Fastasys.Modules.HeroForce.Persistence;

/// <summary>
/// A category of hero force tasks (the previous system: gdscategories), e.g. "Forplejning". The previous system has no page for them; the 7
/// The previous system categories are seeded. The schema was approved on 2026-11-26. The scaffold HeroForceCategory stays until the
/// hero force itself is ported.
/// </summary>
[Table("hero_force_categories")]
internal class HeroTaskCategory
{
    public const int MaxNameLength = 64;

    // Ids 1-7 are the seeded the previous system categories; new ones start at 8
    public const int FirstNewId = 8;

    public int Id { get; set; }

    // The previous system: name_da / name_en, varchar(64)
    [MaxLength(MaxNameLength)]
    public string NameDanish { get; set; } = string.Empty;

    [MaxLength(MaxNameLength)]
    public string NameEnglish { get; set; } = string.Empty;
}



/// <summary>
/// When a participant can help the hero force (the previous system: deltagere_gdstilmeldinger, "Heltestyrken, Tilmeldinger"): a
/// day, a part of it and a task category, or any category (the previous system category 0, which the signup writes).
/// </summary>
[Table("participant_hero_availability")]
internal class ParticipantHeroAvailability
{
    public int Id { get; set; }

    public int ParticipantId { get; set; }
    public virtual HeroParticipantReference Participant { get; set; } = null!;

    // The previous system: the date of period ("2027-03-24 7-12"), a day in Denmark
    public DateOnly Date { get; set; }

    // The previous system: the hours of period
    public HeroPeriod Period { get; set; }

    // The previous system: category_id; null is any category (the previous system 0)
    public int? CategoryId { get; set; }
    public virtual HeroTaskCategory? Category { get; set; }
}

internal sealed class HeroParticipantReference { public int Id { get; set; } }
