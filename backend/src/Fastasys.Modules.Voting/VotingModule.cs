using Fastasys.ApiService.Modules.Voting.Boardgames;
using Fastasys.Modules.Voting.Contracts;
using Fastasys.Modules.Voting.Persistence;
using Fastasys.Modules.Voting.Scenario;
using Fastasys.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Modules.Voting;

public static class VotingModule
{
    public static IServiceCollection AddVotingModule(this IServiceCollection services) =>
        services.AddModuleDbContext<VotingDbContext>(VotingDbContext.HistoryTable, "VotingFallback")
            .AddScoped<ScenarioVotingFacts>()
            .AddScoped<IScenarioVoting, ScenarioVotingOperations>()
            .AddScoped<IBoardgameVotingSnapshot, BoardgameVotingSnapshot>();
}
