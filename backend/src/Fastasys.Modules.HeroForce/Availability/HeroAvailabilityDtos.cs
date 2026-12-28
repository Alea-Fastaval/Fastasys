using Fastasys.ApiService.Modules.HeroForce.Contracts;

namespace Fastasys.ApiService.Modules.HeroForce.Availability;

// A category in the edit page's select (the previous system gdscategories.name_da)
public record HeroTaskCategoryDto(int Id, string NameDanish);

// The previous system deltager/updategdstilmeldinger/:id: ("Opdater Heltestyrke Tilmeldinger"): the participant's periods by day
// and time, and the categories in id order
public record ParticipantHeroAvailabilityDto(
    int ParticipantId,
    IReadOnlyList<HeroAvailabilityDto> Availability,
    IReadOnlyList<HeroTaskCategoryDto> Categories
);

// The page's "Opdater": the periods the participant should have
public record UpdateParticipantHeroAvailabilityDto(IReadOnlyList<HeroAvailabilityFieldsDto>? Availability);
