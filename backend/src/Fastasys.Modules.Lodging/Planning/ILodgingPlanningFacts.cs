using Fastasys.ApiService.Modules.Lodging.Contracts;
using Fastasys.ApiService.Modules.Lodging.Domain;

namespace Fastasys.ApiService.Modules.Lodging.Planning;

public interface ILodgingPlanningFacts
{
    Task<LodgingCalendar> CalendarAsync(CancellationToken ct);
    Task<LodgingSnapshot> SnapshotAsync(LodgingCalendar calendar, CancellationToken ct);
}
