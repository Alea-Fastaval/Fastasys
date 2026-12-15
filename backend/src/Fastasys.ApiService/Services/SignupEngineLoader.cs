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
        FastasysDbContext db,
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
                module.Key == SignupPublicContent.MainConfigKey
                || module.Key == SignupPublicContent.ActivitiesConfigKey
                || module.Key == SignupPublicContent.HeroConfigKey
            )
            .ToDictionaryAsync(module => module.Key, module => module.Definition, ct);

        // The main module as the signup reads it, since the form's config rules compare its computed values
        var mainValues = await MainConfigValuesAsync(db, status, ct);
        var main = modules.TryGetValue(SignupPublicContent.MainConfigKey, out var mainDefinition)
            ? SignupPublicContent.MainConfig(mainDefinition, mainValues)
            : [];
        var activities = modules.TryGetValue(SignupPublicContent.ActivitiesConfigKey, out var activitiesDefinition)
            ? SignupFormJson.ParseConfig(activitiesDefinition)
            : [];
        var hero = modules.TryGetValue(SignupPublicContent.HeroConfigKey, out var heroDefinition)
            ? SignupFormJson.ParseConfig(heroDefinition)
            : null;
        var dayCutoff = SignupPublicContent.NumberOf(activities["day_cutoff"]);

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
        // filled them (the previous system: max_signups, 0 = no limit). Annulled participants aren't counted (agreed 2026-12-06).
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
                schedule.Activity.Type,
                schedule.Activity.CanSignUp,
                schedule.Activity.IsTimeExclusive,
                schedule.Activity.GameMasterLanguage,
                schedule.Activity.MaxPlayersPerTeam,
                schedule.StartTime,
                schedule.EndTime,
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
            JuniorMinimum = SignupPublicContent.NumberOf(activities["junior_min"]),
            Hero = hero == null ? null : HeroGridOf(hero),
            IsLate = status.IsLateSignup,
            IsJuniorOpen = status.IsJuniorSignupOpen,
            ConventionStart = status.ConventionStart,
            ConventionEnd = status.ConventionEnd,
            Today = ParticipantRules.DanishDate(nowUtc),
            JuniorParticipantCount = mainValues.JuniorParticipantCount,
            Tickets = tickets,
            CategoryIds = (await db.ParticipantCategories.Select(category => category.Id).ToListAsync(ct)).ToHashSet(),
            CountryCodes = mainValues.Countries.Select(country => country.Code).ToHashSet(),
            OrganizerAreaIds = mainValues.OrganizerAreas.Select(area => area.Id).ToHashSet(),
            GameIds = mainValues.GameTitles.Select(title => title.Id).ToHashSet(),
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
                        .ToList(),
                    type.IsRequired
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
                    run.MaxSignups != 0 && run.Players >= run.MaxSignups,
                    run.Type,
                    run.CanSignUp,
                    run.IsTimeExclusive,
                    run.GameMasterLanguage,
                    run.MaxSignups,
                    run.MaxPlayersPerTeam,
                    SignupPublicContent.ConventionDay(run.StartTime, dayCutoff),
                    DateTime.SpecifyKind(run.StartTime, DateTimeKind.Utc),
                    DateTime.SpecifyKind(run.EndTime, DateTimeKind.Utc)
                )
            ),
        };
    }

    // The hero module's min_select and time slots ({infosys_id, skip}); a slot without an id can't be ticked
    public static SignupEngine.HeroGrid HeroGridOf(JsonObject hero) =>
        new(
            SignupPublicContent.NumberOf(hero["min_select"]),
            hero["times"] is JsonArray times
                ?
                [
                    .. times
                        .OfType<JsonObject>()
                        .Where(slot => SignupEngine.TextOf(slot[SignupItemDefinition.StoredFieldKeyProperty]) != null)
                        .Select(slot => new SignupEngine.HeroSlot(
                            SignupEngine.TextOf(slot[SignupItemDefinition.StoredFieldKeyProperty])!,
                            SignupPublicContent.NumberOf(slot["skip"])
                        )),
                ]
                : []
        );

    /// <summary>
    /// The values the previous system's getConfig('main') looked up (api/signup/config/main). The previous system's counts included annulled
    /// participants; Fastasys leaves them out (agreed deviation).
    /// </summary>
    public static async Task<SignupPublicContent.MainConfigValues> MainConfigValuesAsync(
        FastasysDbContext db,
        SignupStatusDto status,
        CancellationToken ct
    )
    {
        var organizerAreas = await db
            .OrganizerAreas.AsNoTracking()
            .Where(area => !area.IsArchived)
            .OrderBy(area => area.Id)
            .Select(area => new
            {
                area.Id,
                area.NameDanish,
                area.NameEnglish,
            })
            .ToListAsync(ct);
        var countries = await db
            .Countries.AsNoTracking()
            .Select(country => new
            {
                country.Code,
                country.NameDanish,
                country.NameEnglish,
            })
            .ToListAsync(ct);
        // The previous system: the titles of the board games and scenarios (type braet or rolle), hidden ones too
        var gameTitles = await db
            .Activities.AsNoTracking()
            .Where(activity => activity.Type == ActivityType.BoardGame || activity.Type == ActivityType.Scenario)
            .OrderBy(activity => activity.Id)
            .Select(activity => new
            {
                activity.Id,
                activity.Title,
                activity.TitleEnglish,
            })
            .ToListAsync(ct);
        var bankFees = await db
            .TicketTypes.AsNoTracking()
            .Where(type => type.Kind == TicketKind.BankFee && type.IsOfferedInSignup)
            .Select(type => type.Price)
            .Take(2)
            .ToListAsync(ct);

        return new SignupPublicContent.MainConfigValues
        {
            SignupEnd = status.SignupEnd,
            PayByDay = status.PayByDay,
            ConventionStart = status.ConventionStart,
            // The previous system: open from con.juniorsignup; Fastasys's junior signup also needs the signup to be open
            IsJuniorSignupOpen = status.IsJuniorSignupOpen,
            JuniorSignupStart = status.JuniorSignupStart is { } instant
                ? SignupOpeningRules.UtcToCopenhagen(instant)
                : null,
            OrganizerAreas = [.. organizerAreas.Select(area => (area.Id, area.NameDanish, area.NameEnglish))],
            Countries =
            [
                .. countries
                    .OrderBy(country => country.Code, StringComparer.Ordinal)
                    .Select(country => (country.Code, country.NameDanish, country.NameEnglish)),
            ],
            GameTitles = [.. gameTitles.Select(title => (title.Id, title.Title, title.TitleEnglish))],
            FinancialSupportCount = await db.Participants.CountAsync(
                participant => participant.FinancialSupport && !participant.IsAnnulled,
                ct
            ),
            JuniorParticipantCount = await db.Participants.CountAsync(
                participant => participant.CategoryId == ParticipantCategory.JuniorId && !participant.IsAnnulled,
                ct
            ),
            // The previous system counted the participants' tickets of the type named "Fastavalbussen"
            BusTicketCount = await db.ParticipantTickets.CountAsync(
                ticket => ticket.TicketType.Kind == TicketKind.Bus && !ticket.Participant.IsAnnulled,
                ct
            ),
            // The previous system used the type named "Bankoverførselsgebyr" when there was exactly one
            BankFee = bankFees.Count == 1 ? bankFees[0] : null,
        };
    }

    private static WearRules.Attribute ToRule(WearAttribute attribute) =>
        new(attribute.Id, attribute.Kind, attribute.NameDanish, attribute.Position);
}
