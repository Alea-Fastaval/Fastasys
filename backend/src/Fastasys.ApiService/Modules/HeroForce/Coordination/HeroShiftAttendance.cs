using Fastasys.ApiService.Data;
using Fastasys.ApiService.Conventions;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Modules.HeroForce.Coordination;

public sealed class HeroShiftAttendance(FastasysDbContext db, IParticipantTicketFacts tickets, IOptions<ConventionOptions> convention)
{
    public async Task<int[]> ReadAsync(DateTime start, CancellationToken ct, int? participantId = null)
    {
        var day = ConventionTime.DateFromStoredUtc(start);
        var dates = await ConventionOptions.ReadEffectiveAsync(db, convention.Value, ct);
        return await tickets.ReadAttendingAsync(day, dates.Start, dates.End, ct, participantId);
    }
}
