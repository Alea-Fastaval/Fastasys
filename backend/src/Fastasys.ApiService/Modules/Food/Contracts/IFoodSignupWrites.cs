namespace Fastasys.ApiService.Modules.Food.Contracts;

public readonly record struct FoodOrderKey(int FoodTypeId, DateTime Date);

public interface IFoodSignupWrites
{
    // Stage only the already-loaded reviewed orders; the signup workflow owns its commit.
    void StageReviewedOrders(int participantId, IReadOnlyCollection<FoodOrderKey> reviewed, IReadOnlyCollection<FoodOrderKey> wanted);
}
