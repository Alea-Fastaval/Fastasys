using System.Data.Common;
using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Fastasys.Modules.HeroForce.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.HeroForce.Availability;

internal sealed record ReviewedHeroChanges(HeroAvailabilityKey[] Remove, HeroAvailabilityKey[] Add)
{
    internal static ReviewedHeroChanges Plan(IEnumerable<HeroAvailabilityKey> current, IReadOnlyCollection<HeroAvailabilityKey> reviewed, IReadOnlyCollection<HeroAvailabilityKey> wanted)
    {
        var before = reviewed.ToHashSet();
        if (!before.IsSubsetOf(current.ToHashSet())) throw new DbUpdateConcurrencyException("Reviewed hero availability changed before confirmation.");
        var requested = wanted.ToHashSet();
        return new(before.Except(requested).ToArray(), requested.Except(before).OrderBy(key => key.Date).ToArray());
    }
}

internal sealed class HeroSignupWrites : IHeroSignupWrites, IHeroParticipantRemoval, IHeroYearResetWrites
{
    public async Task WriteReviewedAvailabilityAsync(int participantId, IReadOnlyCollection<HeroAvailabilityKey> reviewed,
        IReadOnlyCollection<HeroAvailabilityKey> wanted, DbTransaction? transaction, CancellationToken ct)
    {
        if (transaction is null) throw new InvalidOperationException("Hero availability writes require the shared signup transaction.");
        await using var shared = await ModuleDbContexts.EnlistPostgresAsync<HeroDbContext>(transaction, options => new(options), ct);
        var current = await shared.ParticipantHeroAvailability.Where(row => row.ParticipantId == participantId && row.CategoryId == null).ToListAsync(ct);
        var plan = ReviewedHeroChanges.Plan(current.Select(row => new HeroAvailabilityKey(row.Date, row.Period)), reviewed, wanted);
        var removed = plan.Remove.ToHashSet();
        shared.ParticipantHeroAvailability.RemoveRange(current.Where(row => removed.Contains(new(row.Date, row.Period))));
        foreach (var key in plan.Add)
            shared.ParticipantHeroAvailability.Add(new ParticipantHeroAvailability { ParticipantId = participantId, Date = key.Date, Period = key.Period });
        await shared.SaveChangesAsync(ct);
    }

    public async Task RemoveAsync(int participantId, DbTransaction? transaction, CancellationToken ct)
    {
        if (transaction is null) throw new InvalidOperationException("Hero availability removal requires the shared participant deletion transaction.");
        await using var shared = await ModuleDbContexts.EnlistPostgresAsync<HeroDbContext>(transaction, options => new(options), ct);
        await shared.ParticipantHeroAvailability.Where(row => row.ParticipantId == participantId).ExecuteDeleteAsync(ct);
    }
    public async Task ClearAssignmentsAsync(DbTransaction? transaction, CancellationToken ct)
    {
        if (transaction is null) throw new InvalidOperationException("Hero shift cleanup requires the shared year-reset transaction.");
        await using var shared = await ModuleDbContexts.EnlistPostgresAsync<HeroDbContext>(transaction, options => new(options), ct);
        await shared.HeroForceShiftParticipants.ExecuteDeleteAsync(ct);
    }
}
