using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;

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

        ReplaceTickets(db, participant, plan);
        if (plan.ReplacesFoods)
        {
            ReplaceFoods(db, participant, plan);
        }
        if (plan.ReplacesWishes)
        {
            ReplaceWishes(db, participant, plan, context);
        }
        if (plan.ReplacesWearOrders)
        {
            ReplaceWearOrders(db, participant, plan);
        }
        if (plan.ReplacesHeroAvailability)
        {
            ReplaceHeroAvailability(db, participant, plan);
        }
    }

    // The tickets the signup gives and the ones it keeps (the previous system: removeEntranceExcept, then setIndgang)
    private static void ReplaceTickets(FastasysDbContext db, Participant participant, SignupEngine.Plan plan)
    {
        var wanted = plan.TicketTypeIds.Concat(plan.KeptTicketTypeIds).ToHashSet();
        foreach (var ticket in participant.Tickets.Where(ticket => !wanted.Contains(ticket.TicketTypeId)).ToList())
        {
            db.ParticipantTickets.Remove(ticket);
        }

        var had = participant.Tickets.Select(ticket => ticket.TicketTypeId).ToHashSet();
        foreach (var id in wanted.Where(id => !had.Contains(id)).Order())
        {
            db.ParticipantTickets.Add(new ParticipantTicket { ParticipantId = participant.Id, TicketTypeId = id });
        }
    }

    // The previous system removeOrderedFood: the orders of food types that aren't hidden (here: active) are replaced
    private static void ReplaceFoods(FastasysDbContext db, Participant participant, SignupEngine.Plan plan)
    {
        var wanted = plan.Foods.Select(food => (food.FoodTypeId, Date: FoodOrders.OrderDate(food.Date))).ToHashSet();
        var replaced = participant.Foods.Where(food => food.FoodType?.IsActive != false).ToList();
        foreach (var food in replaced.Where(food => !wanted.Contains((food.FoodTypeId, food.Date))))
        {
            db.ParticipantFoods.Remove(food);
        }

        var had = participant.Foods.Select(food => (food.FoodTypeId, food.Date)).ToHashSet();
        foreach (var (foodTypeId, date) in wanted.Where(food => !had.Contains(food)).OrderBy(food => food.Date))
        {
            db.ParticipantFoods.Add(
                new ParticipantFood
                {
                    ParticipantId = participant.Id,
                    FoodTypeId = foodTypeId,
                    Date = date,
                    Quantity = 1,
                }
            );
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

    // The previous system removeAllWear. An order with the same price, amount and attributes as one in the signup is kept as it is.
    private static void ReplaceWearOrders(FastasysDbContext db, Participant participant, SignupEngine.Plan plan)
    {
        var unmatched = participant.WearOrders.OrderBy(order => order.Id).ToList();
        var added = new List<SignupEngine.PlannedWearOrder>();
        foreach (var planned in plan.WearOrders)
        {
            var same = unmatched.FirstOrDefault(order =>
                order.WearPriceId == planned.WearPriceId
                && order.Amount == planned.Amount
                && order
                    .Attributes.Select(attribute => attribute.AttributeId)
                    .Order()
                    .SequenceEqual(planned.AttributeIds.Distinct().Order())
            );
            if (same != null)
            {
                unmatched.Remove(same);
            }
            else
            {
                added.Add(planned);
            }
        }

        foreach (var order in unmatched)
        {
            db.ParticipantWearOrders.Remove(order);
        }
        foreach (var planned in added)
        {
            var order = new ParticipantWearOrder
            {
                ParticipantId = participant.Id,
                WearPriceId = planned.WearPriceId,
                Amount = planned.Amount,
            };
            foreach (var attributeId in planned.AttributeIds.Distinct())
            {
                order.Attributes.Add(new ParticipantWearOrderAttribute { AttributeId = attributeId });
            }
            db.ParticipantWearOrders.Add(order);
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
