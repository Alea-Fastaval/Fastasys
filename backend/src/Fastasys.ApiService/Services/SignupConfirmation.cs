using Fastasys.ApiService.Modules.Wear.Contracts;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;

namespace Fastasys.ApiService.Services;

/// <summary>
/// Writes a confirmed signup's <see cref="SignupEngine.Plan"/> to the participant (the previous system wrote it piece by piece while
/// applySignup ran, with no transaction; B1). The caller saves, inside its transaction. A row that stays the same is
/// kept rather than deleted and added again, so a meal or wear already handed out keeps that.
/// </summary>
public static class SignupConfirmation
{
    // participant: tracked and in the database, loaded with SignupPrefill.WithSignup (a new one has empty collections)
    public static void Apply(
        FastasysDbContext db,
        ITicketAssignmentWrites ticketWrites,
        IFoodSignupWrites foodWrites,
        IWearSignupWrites wearWrites,
        Participant participant,
        SignupEngine.Outcome outcome,
        SignupEngine.Context context,
        DateTime nowUtc
    )
    {
        var plan = outcome.Plan;

        // The previous system set signed_up and original_price on every signup
        participant.SignedUpAt = nowUtc;
        participant.UpdatedAt = nowUtc;
        participant.OriginalPrice = plan.OriginalPrice;
        if (plan.GdprAccepted)
        {
            participant.GdprAcceptedAt = nowUtc;
        }
        if (plan.KnowsFastavalFrom is { } knowsFastavalFrom)
        {
            participant.KnowsFastavalFrom = knowsFastavalFrom;
        }

        ticketWrites.StageReviewedReplacement(participant.Id, participant.Tickets.Select(t => t.TicketTypeId).ToArray(),
            plan.TicketTypeIds.Concat(plan.KeptTicketTypeIds).ToArray());
        if (plan.ReplacesFoods)
        {
            foodWrites.StageReviewedOrders(participant.Id, participant.Foods.Select(food => new FoodOrderKey(food.FoodTypeId, food.Date)).ToArray(),
                plan.Foods.Select(food => new FoodOrderKey(food.FoodTypeId, FoodDates.OrderDate(food.Date))).ToArray());
        }
        if (plan.ReplacesWishes)
        {
            ReplaceWishes(db, participant, plan, context);
        }
        if (plan.ReplacesWearOrders)
        {
            wearWrites.StageReviewedOrders(participant.Id, participant.WearOrders.Select(order => order.Id).ToArray(), plan.WearOrders);
        }
        if (plan.ReplacesHeroAvailability)
        {
            ReplaceHeroAvailability(db, participant, plan);
        }
    }

    // The previous system removeActivitySignups removed every wish. Only wishes on runs the signup offers are replaced: one on a
    // cancelled or hidden run, or an activity without signup, can't be sent by the form, so it stays (agreed 2026-12-07:
    // keep what the form can't send).
    private static void ReplaceWishes(
        FastasysDbContext db,
        Participant participant,
        SignupEngine.Plan plan,
        SignupEngine.Context context
    )
    {
        var wanted = new Dictionary<(int ScheduleId, RunSeatRole Role), int>();
        foreach (var wish in plan.Wishes)
        {
            wanted.TryAdd((wish.ScheduleId, wish.Role), wish.Priority);
        }

        var replaced = participant
            .Signups.Where(wish => context.Runs.TryGetValue(wish.ScheduleId, out var run) && run.CanSignUp)
            .ToList();
        foreach (var wish in replaced)
        {
            if (wanted.TryGetValue((wish.ScheduleId, wish.Role), out var priority))
            {
                wish.Priority = priority;
            }
            else
            {
                db.ScheduleSignups.Remove(wish);
            }
        }

        var had = participant.Signups.Select(wish => (wish.ScheduleId, wish.Role)).ToHashSet();
        foreach (var ((scheduleId, role), priority) in wanted.Where(wish => !had.Contains(wish.Key)))
        {
            db.ScheduleSignups.Add(
                new ScheduleSignup
                {
                    ParticipantId = participant.Id,
                    ScheduleId = scheduleId,
                    Role = role,
                    Priority = priority,
                }
            );
        }
    }

    // The previous system removeDiySignup removed all of it. The signup gives availability for any category; availability for a
    // category was added by staff and can't be sent by the form, so it stays.
    private static void ReplaceHeroAvailability(FastasysDbContext db, Participant participant, SignupEngine.Plan plan)
    {
        var wanted = plan.HeroAvailability.Select(hero => (hero.Date, hero.Period)).ToHashSet();
        var replaced = participant.HeroAvailability.Where(hero => hero.CategoryId == null).ToList();
        foreach (var hero in replaced.Where(hero => !wanted.Contains((hero.Date, hero.Period))))
        {
            db.ParticipantHeroAvailability.Remove(hero);
        }

        var had = replaced.Select(hero => (hero.Date, hero.Period)).ToHashSet();
        foreach (var (date, period) in wanted.Where(hero => !had.Contains(hero)).OrderBy(hero => hero.Date))
        {
            db.ParticipantHeroAvailability.Add(
                new ParticipantHeroAvailability
                {
                    ParticipantId = participant.Id,
                    Date = date,
                    Period = period,
                }
            );
        }
    }
}
