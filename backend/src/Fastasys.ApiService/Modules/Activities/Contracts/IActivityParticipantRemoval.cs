namespace Fastasys.ApiService.Modules.Activities.Contracts;

public interface IActivityParticipantRemoval
{
    // Stage activity-owned dependent rows for deletion in the shared unit of work.
    // Do not save independently: participant removal must succeed or fail as one operation.
    void StageRemoval(int participantId);
}
