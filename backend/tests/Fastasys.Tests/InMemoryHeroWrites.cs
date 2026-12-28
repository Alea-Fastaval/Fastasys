using System.Data.Common;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.HeroForce.Availability;
using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Tests;

// Existing fast, synthetic workflow fixture. The PostgreSQL cases execute the real owned persistence.
internal sealed class InMemoryHeroWrites(FastasysDbContext db) : IHeroSignupWrites, IHeroParticipantRemoval, IHeroYearResetWrites
{
    internal static void Register(IServiceCollection services)
    {
        services.AddScoped<IHeroSignupWrites, InMemoryHeroWrites>();
        services.AddScoped<IHeroParticipantRemoval, InMemoryHeroWrites>();
        services.AddScoped<IHeroYearResetWrites, InMemoryHeroWrites>();
    }

    public Task WriteReviewedAvailabilityAsync(int participantId, IReadOnlyCollection<HeroAvailabilityKey> reviewed,
        IReadOnlyCollection<HeroAvailabilityKey> wanted, DbTransaction? transaction, CancellationToken ct)
    {
        var current = db.ParticipantHeroAvailability.Local.Where(row => row.ParticipantId == participantId && row.CategoryId == null).ToArray();
        var plan = ReviewedHeroChanges.Plan(current.Select(row => new HeroAvailabilityKey(row.Date, row.Period)), reviewed, wanted);
        var removed = plan.Remove.ToHashSet();
        db.ParticipantHeroAvailability.RemoveRange(current.Where(row => removed.Contains(new(row.Date, row.Period))));
        foreach (var key in plan.Add)
            db.ParticipantHeroAvailability.Add(new ParticipantHeroAvailability { ParticipantId = participantId, Date = key.Date, Period = key.Period });
        return Task.CompletedTask;
    }

    public Task RemoveAsync(int participantId, DbTransaction? transaction, CancellationToken ct)
    {
        db.ParticipantHeroAvailability.RemoveRange(db.ParticipantHeroAvailability.Where(row => row.ParticipantId == participantId));
        return Task.CompletedTask;
    }
    public Task ClearAssignmentsAsync(DbTransaction? transaction, CancellationToken ct)
    {
        db.HeroForceShiftParticipants.RemoveRange(db.HeroForceShiftParticipants);
        return Task.CompletedTask;
    }
}
