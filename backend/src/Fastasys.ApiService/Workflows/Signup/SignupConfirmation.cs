using System.Data.Common;
using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.ReadProjections.Signup;
using Fastasys.ApiService.Modules.Signup.Evaluation;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Wear.Contracts;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;

namespace Fastasys.ApiService.Workflows.Signup;

/// <summary>
/// Writes a confirmed signup's <see cref="SignupEngine.Plan"/> to the participant (the previous system wrote it piece by piece while
/// applySignup ran, with no transaction; B1). The caller saves, inside its transaction. A row that stays the same is
/// kept rather than deleted and added again, so a meal or wear already handed out keeps that.
/// </summary>
public static class SignupConfirmation
{
    // participant: tracked and in the database, loaded with SignupPrefill.WithSignup (a new one has empty collections)
    public static async Task ApplyAsync(
        IActivityWishWrites activityWishes,
        IHeroSignupWrites heroWrites,
        ITicketAssignmentWrites ticketWrites,
        IFoodSignupWrites foodWrites,
        IWearSignupWrites wearWrites,
        Participant participant,
        SignupEngine.Outcome outcome,
        SignupEngine.Context context,
        DbTransaction? transaction, CancellationToken ct
    )
    {
        var plan = outcome.Plan;

        await ticketWrites.ReplaceReviewedAsync(participant.Id, participant.Tickets.Select(t => t.TicketTypeId).ToArray(),
            plan.TicketTypeIds.Concat(plan.KeptTicketTypeIds).ToArray(), transaction, ct);
        if (plan.ReplacesFoods)
        {
            await foodWrites.WriteReviewedOrdersAsync(participant.Id, participant.Foods.Select(food => new FoodOrderKey(food.FoodTypeId, food.Date)).ToArray(),
                plan.Foods.Select(food => new FoodOrderKey(food.FoodTypeId, FoodDates.OrderDate(food.Date))).ToArray(), transaction, ct);
        }
        if (plan.ReplacesWishes)
        {
            await activityWishes.ReplaceReviewedAsync(participant.Id,
                participant.Signups.Select(wish => new ReviewedActivityWish(wish.ScheduleId, wish.Role)).ToArray(),
                context.Runs.Values.Where(run => run.CanSignUp && !context.IsGroupedRun(run)).Select(run => run.Id).ToHashSet(),
                plan.Wishes.Select(wish => new ActivitySignupWish(wish.ScheduleId, wish.Role, wish.Priority)).ToArray(), transaction, ct);
            await activityWishes.ReplaceReviewedGroupsAsync(participant.Id,
                participant.JuniorGroupWishes.Select(wish => new ReviewedJuniorGroupWish(wish.GroupId, wish.Role)).ToArray(),
                context.JuniorGroups.Keys.ToHashSet(), plan.JuniorGroupWishes, transaction, ct);
        }
        if (plan.ReplacesWearOrders)
        {
            await wearWrites.WriteReviewedOrdersAsync(participant.Id, participant.WearOrders.Select(order => order.Id).ToArray(), plan.WearOrders, transaction, ct);
        }
        if (plan.ReplacesHeroAvailability)
        {
            await heroWrites.WriteReviewedAvailabilityAsync(participant.Id,
                participant.HeroAvailability.Where(hero => hero.CategoryId == null).Select(hero => new HeroAvailabilityKey(hero.Date, hero.Period)).ToArray(),
                plan.HeroAvailability.Select(hero => new HeroAvailabilityKey(hero.Date, hero.Period)).ToArray(), transaction, ct);
        }
    }

}
