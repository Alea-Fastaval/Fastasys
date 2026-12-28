using Fastasys.Modules.Voting.Persistence;
using Fastasys.Modules.Voting.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Voting.Scenario;

internal sealed class ScenarioVotingFacts(VotingDbContext db)
{
    public IQueryable<ScenarioSessionFact> Sessions(bool includeCancelled = false, DateTime? endedBy = null)
    {
        var query = db.Schedules.AsNoTracking().Where(s => s.Activity.Type == "Scenario");
        if (!includeCancelled) query = query.Where(s => s.CancelledAt == null);
        if (endedBy is { } end)
            query = query.Where(s => s.EndTime <= end && !s.AdditionalBlocks.Any(block => block.EndTime > end));

        return query.Select(s => new ScenarioSessionFact { Id = s.Id, ActivityId = s.ActivityId, Title = s.Activity.Title, TitleEnglish = s.Activity.TitleEnglish, StartTime = s.StartTime, EndTime = s.EndTime });
    }

    public IQueryable<ScenarioCandidateFact> Candidates() =>
        db.Activities.AsNoTracking().Where(a => a.Type == "Scenario")
            .Select(a => new ScenarioCandidateFact { Id = a.Id, Title = a.Title, TitleEnglish = a.TitleEnglish });
}
