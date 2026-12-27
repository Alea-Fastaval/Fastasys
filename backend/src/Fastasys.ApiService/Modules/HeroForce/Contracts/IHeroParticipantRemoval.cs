namespace Fastasys.ApiService.Modules.HeroForce.Contracts;

public interface IHeroParticipantRemoval
{
    // Stage availability removal in the participant lifecycle transaction; no independent save.
    void StageRemoval(int participantId);
}
