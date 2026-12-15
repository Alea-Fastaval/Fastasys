using Fastasys.ApiService.Data;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Controllers;

public record DashboardCategoryCount(int Id, string Name, int Count);

public record DashboardDailyCount(DateOnly Date, int Count);

public record DashboardOrderCount(int Id, string Name, string? NameEnglish, string? Size, int Ordered, int? HandedOut = null);

public record DashboardRegistrations(
    int Total,
    int Last24Hours,
    int Last7Days,
    IReadOnlyList<DashboardDailyCount> ByDay,
    IReadOnlyList<DashboardCategoryCount> ByCategory,
    DateOnly AgeReferenceDate,
    IReadOnlyList<int> AgeBands,
    int UnknownAge,
    double? AverageAge
);

public record DashboardCheckIns(int Total, int Last24Hours, int Last72Hours, int? NoShows);

public record DashboardDto(
    DashboardRegistrations Registrations,
    DashboardCheckIns CheckIns,
    IReadOnlyList<DashboardOrderCount> Wear,
    IReadOnlyList<DashboardOrderCount> Food
);

[ApiController]
[Authorize]
[Route("api/dashboard")]
public class DashboardController(FastasysDbContext db, IOptions<ConventionOptions> convention, TimeProvider clock) : ControllerBase
{
    private static readonly TimeZoneInfo Copenhagen = TimeZoneInfo.FindSystemTimeZoneById("Europe/Copenhagen");

    [HttpGet]
    public async Task<DashboardDto> Get(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var dates = await ConventionOptions.ReadEffectiveAsync(db, convention.Value, cancellationToken);
        var start = dates.Start;
        // The current deployment stores a single convention's records. Ordinary signup closing dates do not exclude late or door signups.
        var participants = await db.Participants
            .AsNoTracking()
            .Where(p => !p.IsAnnulled)
            .Select(p => new { p.SignedUpAt, p.CategoryId, p.BirthDate, p.CheckedInAt, p.AmountPaid })
            .ToListAsync(cancellationToken);

        var signups = participants.Where(p => p.SignedUpAt > DateTime.MinValue && p.SignedUpAt <= now).ToArray();
        var countsByCategory = signups.GroupBy(p => p.CategoryId).ToDictionary(group => group.Key, group => group.Count());
        var categories = await db.ParticipantCategories.AsNoTracking().OrderBy(c => c.Id).ToListAsync(cancellationToken);
        var ageReferenceDate = start ?? DanishDate(now);
        var ages = signups.Select(p => ParticipantRules.AgeOn(p.BirthDate, ageReferenceDate)).OfType<int>().Where(age => age >= 0).ToArray();
        var ageBands = new int[6];
        foreach (var age in ages)
            ageBands[Math.Min(age / 10, ageBands.Length - 1)]++;

        var registrations = new DashboardRegistrations(
            signups.Length,
            signups.Count(p => p.SignedUpAt >= now.AddHours(-24)),
            signups.Count(p => p.SignedUpAt >= now.AddDays(-7)),
            signups.GroupBy(p => DanishDate(p.SignedUpAt))
                .OrderBy(group => group.Key)
                .Select(group => new DashboardDailyCount(group.Key, group.Count())).ToArray(),
            categories.Select(c => new DashboardCategoryCount(c.Id, c.Name, countsByCategory.GetValueOrDefault(c.Id))).ToArray(),
            ageReferenceDate,
            ageBands,
            signups.Length - ages.Length,
            ages.Length > 0 ? Math.Round(ages.Average(), 1) : null
        );

        var checkIns = participants.Select(p => p.CheckedInAt).OfType<DateTime>()
            .Where(time => time > DateTime.MinValue && time <= now).ToArray();
        var arrivals = new DashboardCheckIns(
            checkIns.Length,
            checkIns.Count(time => time >= now.AddHours(-24)),
            checkIns.Count(time => time >= now.AddHours(-72)),
            // The configured end is the last day, inclusive, in Copenhagen. A partially paid registration counts;
            // current unpaid, cancelled, and checked-in participants do not.
            dates.End is { } end && DanishDate(now) > end
                ? signups.Count(p => DanishDate(p.SignedUpAt) <= end && p.AmountPaid > 0 && p.CheckedInAt == null)
                : null
        );

        // One row per wear type, in the order of the wear pages; the sizes are on the wear breakdown page
        var wear = await db.WearTypes.AsNoTracking().OrderBy(type => type.Position).ThenBy(type => type.Id)
            .Select(type => new DashboardOrderCount(type.Id, type.NameDanish, type.NameEnglish, null,
                db.ParticipantWearOrders
                    .Where(order => order.WearPrice.WearTypeId == type.Id && !order.Participant.IsAnnulled)
                    .Sum(order => order.Amount),
                db.ParticipantWearOrders
                    .Where(order => order.WearPrice.WearTypeId == type.Id && !order.Participant.IsAnnulled && order.IsReceived)
                    .Sum(order => order.Amount)))
            .ToListAsync(cancellationToken);
        var food = await db.FoodTypes.AsNoTracking().OrderBy(type => type.Name)
            .Select(type => new DashboardOrderCount(type.Id, type.Name, type.NameEnglish, null,
                type.ParticipantFoodOrders.Where(order => !order.Participant.IsAnnulled).Sum(order => order.Quantity),
                type.ParticipantFoodOrders.Where(order => !order.Participant.IsAnnulled)
                    .SelectMany(order => order.Handouts).Count(handout => handout.UndoneAt == null)))
            .ToListAsync(cancellationToken);

        return new DashboardDto(registrations, arrivals, wear, food);
    }

    private static DateOnly DanishDate(DateTime utc) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utc, Copenhagen));
}
