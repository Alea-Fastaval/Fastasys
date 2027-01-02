using Fastasys.ApiService.Conventions;
using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
using Fastasys.ApiService.Services;
using Fastasys.ApiService.Modules.Signup.Contracts;
using Fastasys.ApiService.Modules.Signup.Forms;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Wear.Contracts;
using System.Text.Json.Nodes;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Signup.Evaluation;

/// <summary>
/// Loads what the signup engine reads (<see cref="SignupEngine.Context"/>) from the database: the form, the ticket
/// types, food, wear and runs the signup offers, and the lists the fields are checked against.
/// </summary>
public static class SignupEngineLoader
{
    // participantId: the participant who edits their signup, whose own wishes don't fill a run; null for a new one
    public static async Task<SignupEngine.Context> LoadAsync(
        FastasysDbContext db,
        ITicketCatalog ticketCatalog,
        IFoodCatalog foodCatalog,
        IWearCatalog wearCatalog,
        IActivitySignupFacts activityFacts,
        IOrganizerAreaFacts areaFacts,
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
        var mainValues = await MainConfigValuesAsync(db, ticketCatalog, areaFacts, status, ct);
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

        var tickets = await ticketCatalog.ReadOfferedAsync(ct);

        var servings = await foodCatalog.ReadSignupServingsAsync(ct);
        var retainedFood = participantId is { } ownId ? await foodCatalog.ReadRetainedSignupOrdersAsync(ownId, ct) : [];

        var wear = await wearCatalog.ReadOptionsAsync(ct);

        var runs = await activityFacts.ReadRunsAsync(participantId, ct);
        var groups = await activityFacts.ReadJuniorSignupGroupsAsync(participantId, ct);
        var runOptions = runs.ToDictionary(run => run.Id, run => RunOptionOf(run, dayCutoff));

        return new SignupEngine.Context
        {
            Pages = pages.ToDictionary(
                page => page.Key,
                page => SignupFormJson.ParsePage(
                    SignupPublicContent.PageForSignup(page.Key, page.Definition, mainConfig: null, isLate: false).ToJsonString()
                )
            ),
            MainConfig = main,
            HasMainConfig = modules.ContainsKey(SignupPublicContent.MainConfigKey),
            ChoiceCount = (activities["choices"]?["prio"]?[language] as JsonArray)?.Count ?? 0,
            JuniorMinimum = SignupPublicContent.NumberOf(activities["junior_min"]),
            ActivityDayCutoff = dayCutoff,
            Hero = hero == null ? null : HeroGridOf(hero),
            IsLate = status.IsLateSignup,
            IsJuniorOpen = status.IsJuniorSignupOpen,
            ConventionStart = status.ConventionStart,
            ConventionEnd = status.ConventionEnd,
            Today = ConventionTime.DateFromStoredUtc(nowUtc),
            JuniorParticipantCount = mainValues.JuniorParticipantCount,
            JuniorReserveCount = mainValues.JuniorReserveCount,
            Tickets = tickets,
            CategoryIds = (await db.ParticipantCategories.Select(category => category.Id).ToListAsync(ct)).ToHashSet(),
            CountryCodes = mainValues.Countries.Select(country => country.Code).ToHashSet(),
            OrganizerAreaIds = mainValues.OrganizerAreas.Select(area => area.Id).ToHashSet(),
            // The active food types of each serving, as api/signup/food
            RetainedFoods = retainedFood,
            Servings = servings.Where(serving => !retainedFood.Any(order => order.Order.MealPeriod == serving.MealPeriod
                && DateOnly.FromDateTime(order.Order.Date) == serving.Date)).ToDictionary(
                serving => serving.Id,
                serving => new ServingOption(
                    serving.Id,
                    serving.Date,
                    serving
                        .Dishes
                        .ToDictionary(
                            type => type.Id,
                            type => new FoodOption(type.Id, type.Price, type.MealPeriod)
                        )
                )
            ),
            Wear = wear.Options,
            WearAttributes = wear.Attributes,
            Runs = runOptions,
            GroupedDays = groups.Select(group => (group.ActivityId, group.ConventionDay)).ToHashSet(),
            JuniorGroups = groups.Select(group =>
                {
                    var members = EligibleGroupMembers(group, runs, dayCutoff).ToArray();
                    return new SignupEngine.JuniorGroupOption(group.Id, group.ActivityId, group.ConventionDay,
                        GroupPlayerCapacity(group, members), group.PlayerWishes, members.Select(run => runOptions[run.Id]).ToArray(),
                        group.OwnAssigned, group.CapacityDerived);
                }).Where(group => group.Members.Count > 0).ToDictionary(group => group.Id),
        };
    }

    // The same candidate set drives the public catalogue and authoritative evaluation.
    public static IEnumerable<ActivitySignupRunFact> EligibleGroupMembers(ActivitySignupGroupFact group,
        IEnumerable<ActivitySignupRunFact> runs, int dayCutoff) => runs.Where(run =>
        run.JuniorSignupGroupId == group.Id && group.MemberScheduleIds.Contains(run.Id)
        && run.ActivityId == group.ActivityId && run.Type == ActivityType.Junior && run.CanSignUp
        && (!group.CapacityDerived || run.TeamCount > 0 && run.MaxPlayersPerTeam > 0)
        && SignupPublicContent.ConventionDay(run.StartTime, dayCutoff) == group.ConventionDay);

    public static int GroupPlayerCapacity(ActivitySignupGroupFact group, IEnumerable<ActivitySignupRunFact> members) =>
        group.CapacityDerived
            ? (int)Math.Min(int.MaxValue, members.Sum(member => (long)member.TeamCount * Math.Max(0, member.MaxPlayersPerTeam)))
            : group.MaxPlayerWishes;

    private static SignupEngine.RunOption RunOptionOf(ActivitySignupRunFact run, int dayCutoff) => new(
        run.Id, run.ActivityId, run.MinAge, run.GameMastersPerTeam, run.Price,
        run.MaxSignups != 0 && run.Players >= run.MaxSignups, run.Type, run.CanSignUp, run.IsTimeExclusive,
        run.GameMasterLanguage, run.MaxSignups, run.MaxPlayersPerTeam,
        SignupPublicContent.ConventionDay(run.StartTime, dayCutoff),
        DateTime.SpecifyKind(run.StartTime, DateTimeKind.Utc), DateTime.SpecifyKind(run.EndTime, DateTimeKind.Utc),
        run.AdditionalBlocks, run.JuniorSignupGroupId, run.MaxAge);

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
        ITicketCatalog ticketCatalog,
        IOrganizerAreaFacts areaFacts,
        SignupStatusDto status,
        CancellationToken ct
    )
    {
        var organizerAreas = await areaFacts.ReadActiveAsync(ct);
        var juniorCapacity = await JuniorCapacityFacts.ReadAsync(db, ct);
        var countries = await db
            .Countries.AsNoTracking()
            .Select(country => new
            {
                country.Code,
                country.NameDanish,
                country.NameEnglish,
            })
            .ToListAsync(ct);
        return new SignupPublicContent.MainConfigValues
        {
            SignupEnd = status.SignupEnd,
            PayByDay = status.PayByDay,
            ConventionStart = status.ConventionStart,
            // The previous system: open from con.juniorsignup; Fastasys's junior signup also needs the signup to be open
            IsJuniorSignupOpen = status.IsJuniorSignupOpen,
            JuniorSignupStart = status.JuniorSignupStart is { } instant
                ? ConventionTime.LocalFromUtc(instant)
                : null,
            OrganizerAreas = [.. organizerAreas.Select(area => (area.Id, area.NameDanish, area.NameEnglish))],
            Countries =
            [
                .. countries
                    .OrderBy(country => country.Code, StringComparer.Ordinal)
                    .Select(country => (country.Code, country.NameDanish, country.NameEnglish)),
            ],
            FinancialSupportCount = await db.Participants.CountAsync(
                participant => participant.FinancialSupport && !participant.IsAnnulled,
                ct
            ),
            JuniorParticipantCount = juniorCapacity.Total,
            JuniorReserveCount = juniorCapacity.Reserve,
            // The previous system counted the participants' tickets of the type named "Fastavalbussen"
            BusTicketCount = await ticketCatalog.CountActiveBusTicketsAsync(ct),
            // Exactly one offered bank fee type, otherwise no configured fee.
            BankFee = await ticketCatalog.ReadOfferedBankFeeAsync(ct),
        };
    }

}
