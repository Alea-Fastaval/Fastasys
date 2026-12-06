using System.Text.Json.Nodes;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Services;

/// <summary>
/// Loads what the signup engine reads (<see cref="SignupEngine.Context"/>) from the database: the form, the ticket
/// types, food, wear and runs the signup offers, and the lists the fields are checked against.
/// </summary>
public static class SignupEngineLoader
{
    // participantId: the participant who edits their signup, whose own wishes don't fill a run; null for a new one
    public static async Task<SignupEngine.Context> LoadAsync(
        InfosysDbContext db,
        ConventionOptions convention,
        SignupStatusDto status,
        string language,
        int? participantId,
        DateTime nowUtc,
        CancellationToken ct
    )
    {
        var pages = await db.SignupFormPages.AsNoTracking().ToListAsync(ct);
        var modules = await db
            .SignupConfigModules.AsNoTracking()
            .Where(module =>
                module.Key == SignupPublicContent.MainConfigKey || module.Key == SignupPublicContent.ActivitiesConfigKey
            )
            .ToDictionaryAsync(module => module.Key, module => module.Definition, ct);
        var main = modules.TryGetValue(SignupPublicContent.MainConfigKey, out var mainDefinition)
            ? SignupFormJson.ParseConfig(mainDefinition)
            : [];
        var activities = modules.TryGetValue(SignupPublicContent.ActivitiesConfigKey, out var activitiesDefinition)
            ? SignupFormJson.ParseConfig(activitiesDefinition)
            : [];

        var tickets = await db
            .TicketTypes.AsNoTracking()
            .Where(type => type.IsOfferedInSignup)
            .OrderBy(type => type.Id)
            .Select(type => new SignupEngine.TicketOption(
                type.Id,
                type.Price,
                type.Day,
                type.Kind,
                type.IsAllConvention,
                type.AgeGroup,
                type.IsForAleaMembers,
                type.IsForOrganizers,
                type.IsFastaFamily
            ))
            .ToListAsync(ct);

        var servings = await db.FoodServings.AsNoTracking().Include(serving => serving.FoodTypes).ToListAsync(ct);

        var wearTypes = await db
            .WearTypes.AsNoTracking()
            .Include(type => type.Prices)
            .Include(type => type.VariantAttributes)
                .ThenInclude(variant => variant.Attribute)
            .AsSplitQuery()
            .ToListAsync(ct);
        var wearAttributes = await db.WearAttributes.AsNoTracking().ToListAsync(ct);

        // The runs the signup offers (as api/signup/activities) and whether other participants' wishes to play have
        // filled them (Infosys: max_signups, 0 = no limit). Annulled participants aren't counted (agreed 2026-12-06).
        var runs = await db
            .Schedules.AsNoTracking()
            .Where(schedule =>
                schedule.CancelledAt == null
                && !schedule.Activity.IsHidden
                && schedule.Activity.Type != ActivityType.System
            )
            .Select(schedule => new
            {
                schedule.Id,
                schedule.ActivityId,
                schedule.Activity.MinAge,
                schedule.Activity.GameMastersPerTeam,
                schedule.Activity.Price,
                schedule.Activity.MaxSignups,
                Players = schedule.Signups.Count(signup =>
                    signup.Role == RunSeatRole.Player
                    && !signup.Participant.IsAnnulled
                    && signup.ParticipantId != participantId
                ),
            })
            .ToListAsync(ct);

        return new SignupEngine.Context
        {
            Pages = pages.ToDictionary(page => page.Key, page => SignupFormJson.ParsePage(page.Definition)),
            MainConfig = main,
            ChoiceCount = (activities["choices"]?["prio"]?[language] as JsonArray)?.Count ?? 0,
            IsLate = status.IsLateSignup,
            IsJuniorOpen = status.IsJuniorSignupOpen,
            ConventionStart = convention.Start,
            ConventionEnd = convention.End,
            Today = ParticipantRules.DanishDate(nowUtc),
            JuniorParticipantCount = await db.Participants.CountAsync(
                participant => participant.CategoryId == ParticipantCategory.JuniorId && !participant.IsAnnulled,
                ct
            ),
            Tickets = tickets,
            CategoryIds = (await db.ParticipantCategories.Select(category => category.Id).ToListAsync(ct)).ToHashSet(),
            CountryCodes = (await db.Countries.Select(country => country.Code).ToListAsync(ct)).ToHashSet(),
            OrganizerAreaIds = (await db.OrganizerAreas.Select(area => area.Id).ToListAsync(ct)).ToHashSet(),
            GameIds = (
                await db
                    .Activities.Where(activity =>
                        activity.Type == ActivityType.BoardGame || activity.Type == ActivityType.Scenario
                    )
                    .Select(activity => activity.Id)
                    .ToListAsync(ct)
            ).ToHashSet(),
            // The active food types of each serving, as api/signup/food
            Servings = servings.ToDictionary(
                serving => serving.Id,
                serving => new SignupEngine.ServingOption(
                    serving.Id,
                    serving.Date,
                    serving
                        .FoodTypes.Where(type => type.IsActive)
                        .ToDictionary(
                            type => type.Id,
                            type => new SignupEngine.FoodOption(type.Id, type.Price, type.MealPeriod)
                        )
                )
            ),
            Wear = wearTypes.ToDictionary(
                type => type.Id,
                type => new SignupEngine.WearOption(
                    type.Id,
                    type.MaxOrder,
                    type.Prices.ToDictionary(
                        price => price.ParticipantCategoryId,
                        price => new SignupEngine.WearPriceOption(price.Id, price.Price)
                    ),
                    type.VariantAttributes.Select(variant => new WearRules.VariantAttribute(
                            variant.Variant,
                            ToRule(variant.Attribute)
                        ))
                        .ToList()
                )
            ),
            WearAttributes = wearAttributes.ToDictionary(attribute => attribute.Id, ToRule),
            Runs = runs.ToDictionary(
                run => run.Id,
                run => new SignupEngine.RunOption(
                    run.Id,
                    run.ActivityId,
                    run.MinAge,
                    run.GameMastersPerTeam,
                    run.Price,
                    run.MaxSignups != 0 && run.Players >= run.MaxSignups
                )
            ),
        };
    }

    private static WearRules.Attribute ToRule(WearAttribute attribute) =>
        new(attribute.Id, attribute.Kind, attribute.NameDanish, attribute.Position);
}
