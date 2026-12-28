using Fastasys.ApiService.Modules.Voting.Domain;
using Fastasys.ApiService.Modules.Voting.Scenario;
using Fastasys.Modules.Voting.Contracts;
using Fastasys.Modules.Voting.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Voting.Scenario;

internal sealed class ScenarioVotingOperations(VotingDbContext db, TimeProvider clock, ScenarioVotingFacts activities) : IScenarioVoting
{
    public async Task<IReadOnlyList<ScenarioSessionFact>> SessionsAsync(CancellationToken ct)
    {
        var rows = await activities.Sessions()
            .OrderBy(s => s.StartTime).ThenBy(s => s.Title)
            .ToListAsync(ct);
        return rows;
    }

    public async Task<IssuedBallots> IssueAsync(IssueScenarioBallots request, CancellationToken ct)
    {
        var schedule = await activities.Sessions().SingleOrDefaultAsync(s => s.Id == request.ScheduleId, ct);
        if (schedule is null) return new(VoteOutcome.NotFound);
        var end = new DateTimeOffset(schedule.EndTime, TimeSpan.Zero);
        if (request.Count is < 1 or > 200 || request.ExpiresAt <= clock.GetUtcNow() || request.ExpiresAt <= end
            || request.ExpiresAt > end.AddDays(30))
            return new(VoteOutcome.Invalid);

        var codes = Enumerable.Range(0, request.Count).Select(_ => ScenarioBallotCode.Generate()).ToArray();
        db.ScenarioBallots.AddRange(codes.Select(code => new ScenarioBallot
        {
            CodeHash = ScenarioBallotCode.Hash(code)!,
            ScheduleId = schedule.Id,
            ExpiresAt = request.ExpiresAt.ToUniversalTime(),
        }));
        await db.SaveChangesAsync(ct);
        // Only this response contains the original codes; they are not recoverable from the database.
        return new(VoteOutcome.Recorded, codes);
    }

    public async Task<ScenarioTitle?> InspectAsync(InspectScenarioBallot input, CancellationToken ct)
    {
        var hash = ScenarioBallotCode.Hash(input.Code);
        if (hash is null) return null;
        var candidate = await Available(hash, clock.GetUtcNow()).AsNoTracking()
            .Join(activities.Sessions(), ballot => ballot.ScheduleId, session => session.Id,
                (_, session) => new ScenarioTitle(session.Title, session.TitleEnglish))
            .SingleOrDefaultAsync(ct);
        return candidate;
    }

    public async Task<VoteOutcome> CastAsync(CastScenarioBallot input, CancellationToken ct)
    {
        var hash = ScenarioBallotCode.Hash(input.Code);
        if (hash is null || input.Choice is not { } choice) return VoteOutcome.Invalid;
        var now = clock.GetUtcNow();
        var affected = await Available(hash, now).ExecuteUpdateAsync(
            update => update.SetProperty(b => b.Choice, choice).SetProperty(b => b.CastAt, now),
            ct
        );
        return affected == 1 ? VoteOutcome.Recorded : VoteOutcome.NotFound;
    }

    public async Task<IReadOnlyList<ScenarioVotingResult>> ResultsAsync(CancellationToken ct)
    {
        var ballots = db.ScenarioBallots.Join(activities.Sessions(includeCancelled: true),
            ballot => ballot.ScheduleId, session => session.Id, (ballot, session) => new { session.ActivityId, ballot.Choice });
        var rows = await activities.Candidates().OrderBy(a => a.Title).ThenBy(a => a.Id)
            .Select(a => new ScenarioVotingResult(a.Id, a.Title, a.TitleEnglish,
                ballots.Count(b => b.ActivityId == a.Id),
                ballots.Count(b => b.ActivityId == a.Id && b.Choice == true),
                ballots.Count(b => b.ActivityId == a.Id && b.Choice == false)))
            .ToListAsync(ct);
        return rows;
    }

    private IQueryable<ScenarioBallot> Available(string hash, DateTimeOffset now)
    {
        var eligible = activities.Sessions(endedBy: now.UtcDateTime);
        return db.ScenarioBallots.Where(b => b.CodeHash == hash && b.CastAt == null && b.ExpiresAt > now
            && eligible.Any(session => session.Id == b.ScheduleId));
    }
}
