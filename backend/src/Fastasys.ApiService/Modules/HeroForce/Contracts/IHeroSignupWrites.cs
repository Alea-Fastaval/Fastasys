namespace Fastasys.ApiService.Modules.HeroForce.Contracts;

public readonly record struct HeroAvailabilityKey(DateOnly Date, HeroPeriod Period);

public interface IHeroSignupWrites
{
    void StageReviewedAvailability(int participantId, IReadOnlyCollection<HeroAvailabilityKey> reviewed,
        IReadOnlyCollection<HeroAvailabilityKey> wanted);
}
