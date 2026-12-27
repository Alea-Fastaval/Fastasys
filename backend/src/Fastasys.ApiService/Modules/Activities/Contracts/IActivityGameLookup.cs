namespace Fastasys.ApiService.Modules.Activities.Contracts;

public interface IActivityGameLookup
{
    Task<bool> IsScenarioOrBoardGameAsync(int id);
}
