using System.Data.Common;

namespace Fastasys.ApiService.Modules.HeroForce.Contracts;

public readonly record struct HeroAvailabilityKey(DateOnly Date, HeroPeriod Period);

public interface IHeroSignupWrites
{
    Task WriteReviewedAvailabilityAsync(int participantId, IReadOnlyCollection<HeroAvailabilityKey> reviewed,
        IReadOnlyCollection<HeroAvailabilityKey> wanted, DbTransaction? transaction, CancellationToken ct);
}
