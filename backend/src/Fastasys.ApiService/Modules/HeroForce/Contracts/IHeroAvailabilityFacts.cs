namespace Fastasys.ApiService.Modules.HeroForce.Contracts;

// A period the participant can help: a day, part of the day, and category (null is any category).
public record HeroAvailabilityDto(int? CategoryId, string? CategoryName, DateOnly Date, HeroPeriod Period);
public record HeroAvailabilityFieldsDto(int? CategoryId, DateOnly? Date, HeroPeriod? Period);

public interface IHeroAvailabilityFacts
{
    Task<IReadOnlyList<HeroAvailabilityDto>> ReadAsync(int participantId, CancellationToken ct);
}
