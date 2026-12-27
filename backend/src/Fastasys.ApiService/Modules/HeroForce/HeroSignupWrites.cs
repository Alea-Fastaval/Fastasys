using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.HeroForce.Contracts;

namespace Fastasys.ApiService.Modules.HeroForce;

internal sealed class HeroSignupWrites(FastasysDbContext db) : IHeroSignupWrites
{
    public void StageReviewedAvailability(int participantId, IReadOnlyCollection<HeroAvailabilityKey> reviewed,
        IReadOnlyCollection<HeroAvailabilityKey> wanted)
    {
        var before = reviewed.ToHashSet();
        var current = db.ParticipantHeroAvailability.Local.Where(row => row.ParticipantId == participantId
            && row.CategoryId == null && before.Contains(new(row.Date, row.Period))).ToList();
        if (current.Count != before.Count) throw new InvalidOperationException("Reviewed hero availability must be loaded in the caller's scope.");
        var requested = wanted.ToHashSet();
        foreach (var row in current.Where(row => !requested.Contains(new(row.Date, row.Period))))
            db.ParticipantHeroAvailability.Remove(row);
        foreach (var key in requested.Where(key => !before.Contains(key)).OrderBy(key => key.Date))
            db.ParticipantHeroAvailability.Add(new ParticipantHeroAvailability { ParticipantId = participantId, Date = key.Date, Period = key.Period });
    }
}
