using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Fastasys.ApiService.Modules.HeroForce.Domain;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.HeroForce.Availability;

internal sealed class HeroAvailabilityFacts(FastasysDbContext db) : IHeroAvailabilityFacts
{
    // The participant's periods by day and time (see HeroAvailabilityRules.Order)
    public async Task<IReadOnlyList<HeroAvailabilityDto>> ReadAsync(int participantId, CancellationToken ct)
    {
        var rows = await db
            .ParticipantHeroAvailability.AsNoTracking()
            .Where(a => a.ParticipantId == participantId)
            .Select(a => new HeroAvailabilityDto(
                a.CategoryId,
                a.Category == null ? null : a.Category.NameDanish,
                a.Date,
                a.Period
            ))
            .ToListAsync(ct);
        return HeroAvailabilityRules.Order(rows, r => r.Date, r => r.Period, r => r.CategoryId).ToList();
    }
}
