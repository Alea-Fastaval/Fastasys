using System.ComponentModel.DataAnnotations;

namespace Fastasys.ApiService.Modules.HeroForce.Coordination;

public sealed record CreateCoordinatedHeroShift(
    int CategoryId,
    [Required, StringLength(120)] string Title,
    DateTimeOffset Start,
    DateTimeOffset End,
    [Range(1, 200)] int Capacity,
    [StringLength(120)] string? MeetingPlace = null
);
