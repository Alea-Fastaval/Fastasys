using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
using Fastasys.ApiService.Modules.Signup.Load;
using Fastasys.ApiService.Modules.Signup.Review;
using Fastasys.ApiService.Modules.Signup.Settings;
using Fastasys.ApiService.Modules.Signup.Confirmation;
using Fastasys.ApiService.Workflows.Signup;
using Fastasys.ApiService.ReadProjections.Signup;
using Fastasys.ApiService.Modules.Signup.Evaluation;
using Fastasys.ApiService.Modules.Signup.Contracts;
using Fastasys.ApiService.Modules.Signup.Forms;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Wear.Contracts;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Modules.Signup.Public;

/// <summary>
/// The public signup (the previous system SignupApiController, api/signup/*): the form's pages and settings and what can be chosen
/// in it, and submitting a signup. Anyone may read them, also while the signup is closed, so the client can say so. The
/// client's origins are allowed by CORS (SignupClientOptions), and every IP address has a request limit.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[AllowAnonymous]
[EnableCors(SignupClientOptions.CorsPolicy)]
[EnableRateLimiting(SignupClientOptions.ReadRateLimit)]
public class SignupController(
    FastasysDbContext db, SignupStatusReader statusReader, ITicketCatalog ticketCatalog,
    IFoodCatalog foodCatalog, IWearCatalog wearCatalog, IActivitySignupFacts activityFacts, IOrganizerAreaFacts areaFacts,
    ReviewSignup review, ConfirmSignup confirm, LoadSignup load
) : ControllerBase
{
    // The previous system api/signup/pagelist: the pages by their order
    [HttpGet("pages")]
    public async Task<ActionResult<IReadOnlyList<SignupPageListItemDto>>> GetPages(CancellationToken ct)
    {
        var (isLate, isJuniorOpen) = await StateAsync(ct);
        var definitions = (await db.SignupFormPages.AsNoTracking().ToListAsync(ct)).ToDictionary(page => page.Key, page => SignupFormJson.ParsePage(page.Definition));
        var hidden = SignupPublicContent.HiddenPages(
            await StoredConfigAsync(SignupPublicContent.MainConfigKey, ct),
            isLate,
            isJuniorOpen,
            definitions
        );

        return Ok(
            definitions
                .Where(page => !hidden.Contains(page.Key))
                .Select(page => (page.Key, Definition: page.Value))
                .OrderBy(page => page.Definition.Order)
                .ThenBy(page => page.Key, StringComparer.Ordinal)
                .Select(page => new SignupPageListItemDto(page.Key, page.Definition.Slug, page.Definition.Order))
                .ToList()
        );
    }

    // The previous system api/signup/page/:page_id:: the page in the previous system's shape
    [HttpGet("pages/{key}")]
    public async Task<ActionResult<JsonObject>> GetPage(string key, CancellationToken ct)
    {
        var page = await db.SignupFormPages.AsNoTracking().SingleOrDefaultAsync(page => page.Key == key, ct);
        if (page == null)
        {
            return NotFound(new { message = "Signup page not found" });
        }

        var (isLate, _) = await StateAsync(ct);
        var main = isLate ? await StoredConfigAsync(SignupPublicContent.MainConfigKey, ct) : null;
        return Ok(SignupPublicContent.PageForSignup(key, page.Definition, main, isLate));
    }

    // The previous system api/signup/configlist: the config modules' keys
    [HttpGet("config")]
    public async Task<ActionResult<IReadOnlyList<string>>> GetConfigList(CancellationToken ct)
    {
        var keys = await db.SignupConfigModules.AsNoTracking().Where(module => module.Key != SignupPublicRelease.Key).Select(module => module.Key).ToListAsync(ct);
        return Ok(keys.Order(StringComparer.Ordinal).ToList());
    }

    // The previous system api/signup/config/:module:: the module in the previous system's shape; main with the computed values
    [HttpGet("config/{key}")]
    public async Task<ActionResult<JsonObject>> GetConfig(string key, CancellationToken ct)
    {
        if (key == SignupPublicRelease.Key) return NotFound();
        var module = await db.SignupConfigModules.AsNoTracking().SingleOrDefaultAsync(module => module.Key == key, ct);
        if (module == null)
        {
            return NotFound(new { message = "Signup config module not found" });
        }

        return Ok(
            key == SignupPublicContent.MainConfigKey
                ? SignupPublicContent.MainConfig(module.Definition, await MainConfigValuesAsync(ct))
                : SignupFormJson.ParseConfig(module.Definition)
        );
    }

    // The previous system api/signup/food, with main's food model (agreed 2026-12-06): the servings by date and time, with their
    // active food types. A serving without any is left out, like the previous system's meal times of a hidden food type.
    [HttpGet("food")]
    public async Task<ActionResult<IReadOnlyList<SignupFoodServingDto>>> GetFood(CancellationToken ct)
    {
        var servings = await foodCatalog.ReadSignupServingsAsync(ct);

        return Ok(
            servings
                .Select(serving => new SignupFoodServingDto(
                    serving.Id,
                    serving.Date,
                    serving.MealPeriod,
                    serving.StartsAt,
                    serving.EndsAt,
                    serving
                        .Dishes
                        .Select(type => new SignupFoodTypeDto(
                            type.Id,
                            Texts(type.NameEnglish, type.NameDanish),
                            type.Price,
                            type.Diet,
                            Texts(type.DescriptionEnglish, type.DescriptionDanish)
                        ))
                        .ToList()
                ))
                .Where(serving => serving.FoodTypes.Count > 0)
                .ToList()
        );
    }

    // The previous system api/signup/activities: the activities that aren't hidden or system activities, and their times. A
    // cancelled schedule isn't offered. Continuations stay on the same selectable occurrence.
    [HttpGet("activities")]
    public async Task<ActionResult<SignupActivitiesDto>> GetActivities(CancellationToken ct)
    {
        var dayCutoff = SignupPublicContent.NumberOf(
            (await StoredConfigAsync(SignupPublicContent.ActivitiesConfigKey, ct))?["day_cutoff"]
        );

        var activities = await activityFacts.ReadOffersAsync(ct);
        var titles = activities.ToDictionary(activity => activity.Id, activity => activity.Title);
        var schedules = await activityFacts.ReadRunsAsync(null, ct);
        var groupFacts = await activityFacts.ReadJuniorSignupGroupsAsync(null, ct);
        var groupDays = groupFacts.Select(group => (group.ActivityId, group.ConventionDay)).ToHashSet();
        var groups = groupFacts.Select(group => new
        {
            Group = group,
            Members = SignupEngineLoader.EligibleGroupMembers(group, schedules, dayCutoff).ToArray(),
        })
            .Where(item => item.Members.Length > 0)
            .Select(item => new SignupJuniorGroupDto(item.Group.Id, item.Group.ActivityId, item.Group.ConventionDay,
                item.Group.PlayerWishes, SignupEngineLoader.GroupPlayerCapacity(item.Group, item.Members),
                item.Members.SelectMany(run => run.AdditionalBlocks.Prepend(new ScheduleWindow(run.StartTime, run.EndTime)))
                    .Distinct().OrderBy(window => window.StartsAt).ThenBy(window => window.EndsAt)
                    .Select(window => new SignupRunBlockDto(DateTime.SpecifyKind(window.StartsAt, DateTimeKind.Utc),
                        DateTime.SpecifyKind(window.EndsAt, DateTimeKind.Utc))).ToArray(), item.Group.CapacityDerived))
            .OrderBy(group => group.Day).ThenBy(group => titles[group.ActivityId], StringComparer.Ordinal).ThenBy(group => group.Id).ToArray();

        // The previous system sorted each day's runs by start, end and the activity's Danish title (strcmp)
        var runs = schedules
            .Where(schedule => schedule.JuniorSignupGroupId == null && !groupDays.Contains((schedule.ActivityId,
                SignupPublicContent.ConventionDay(schedule.StartTime, dayCutoff))))
            .Select(schedule => new SignupRunDto(
                schedule.Id,
                schedule.ActivityId,
                SignupPublicContent.ConventionDay(schedule.StartTime, dayCutoff),
                DateTime.SpecifyKind(schedule.StartTime, DateTimeKind.Utc),
                DateTime.SpecifyKind(schedule.EndTime, DateTimeKind.Utc),
                schedule.Players,
                schedule.AdditionalBlocks.Select(block => new SignupRunBlockDto(block.StartsAt, block.EndsAt)).ToList()
            ))
            .OrderBy(run => run.Day)
            .ThenBy(run => run.StartsAt)
            .ThenBy(run => run.EndsAt)
            .ThenBy(run => titles[run.ActivityId], StringComparer.Ordinal)
            .ThenBy(run => run.Id)
            .ToList();

        return Ok(
            new SignupActivitiesDto(
                activities
                    .Select(activity => new SignupActivityDto(
                        activity.Id,
                        activity.Type,
                        Texts(activity.TitleEnglish, activity.Title),
                        Texts(activity.DescriptionEnglish, activity.DescriptionDanish),
                        activity.CanSignUp,
                        activity.IsTimeExclusive,
                        activity.GameMastersPerTeam > 0,
                        activity.MinAge,
                        activity.WordPressId,
                        activity.PlayerLanguage,
                        activity.GameMasterLanguage,
                        activity.MaxSignups,
                        activity.MaxPlayersPerTeam,
                        Texts(activity.ContentWarningsEnglish, activity.ContentWarningsDanish),
                        activity.MaxAge
                    ))
                    .ToList(),
                runs,
                groups
            )
        );
    }

    // The previous system api/signup/wear: every wear type, with its prices per participant category, variants and images
    [HttpGet("wear")]
    public async Task<ActionResult<IReadOnlyList<SignupWearDto>>> GetWear(CancellationToken ct)
    {
        return Ok(await wearCatalog.ReadPublicTypesAsync(ct));
    }

    // A wear image for the signup. The previous system's images were files in its public uploads folder; Fastasys keeps them behind
    // login, so only the images shown for a wear type can be read here.
    [HttpGet("wear-images/{id:int}")]
    public async Task<IActionResult> GetWearImage(int id, CancellationToken ct)
    {
        var image = await wearCatalog.ReadPublicImageAsync(id, ct);
        return image == null ? NotFound(new { message = "Wear image not found" }) : File(image.Data, image.ContentType);
    }

    [HttpPost("quote")]
    [TypeFilter(typeof(RequirePublicSignupRelease))]
    [EnableRateLimiting(SignupClientOptions.QuoteRateLimit)]
    [RequestSizeLimit(SubmitSizeLimit)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<SignupQuoteDto>> Quote(SignupQuoteRequestDto request, CancellationToken ct) =>
        Map(await review.Quote(request, ct));

    [HttpPost("submit")]
    [TypeFilter(typeof(RequirePublicSignupRelease))]
    [EnableRateLimiting(SignupClientOptions.SubmitRateLimit)]
    [RequestSizeLimit(SubmitSizeLimit)]
    public async Task<ActionResult<SignupSubmitResponseDto>> Submit(SignupSubmitRequestDto request, CancellationToken ct) =>
        Map(await review.Submit(request, ClientAddress(), ct, RequirePublicSignupRelease.RequiresRecheck(HttpContext)));

    [HttpPost("confirm")]
    [TypeFilter(typeof(RequirePublicSignupRelease))]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [EnableRateLimiting(SignupClientOptions.SubmitRateLimit)]
    public async Task<ActionResult<SignupConfirmResponseDto>> Confirm(SignupConfirmRequestDto request, CancellationToken ct) =>
        Map(await confirm.Confirm(request, ClientAddress(), ct, RequirePublicSignupRelease.RequiresRecheck(HttpContext)));

    [HttpPost("load")]
    [TypeFilter(typeof(RequirePublicSignupRelease))]
    [EnableRateLimiting(SignupClientOptions.SubmitRateLimit)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<SignupLoadResponseDto>> Load(SignupLoadRequestDto request, CancellationToken ct) =>
        Map(await load.Load(request, ClientAddress(), ct));

    public const int SubmitSizeLimit = 256 * 1024;

    private string ClientAddress() => HttpContext is { } http ? SignupClientAccess.PartitionKey(http) : "unknown";

    private ActionResult<T> Map<T>(SignupOperationResult<T> result)
    {
        if (result.Status == SignupOperationStatus.Success) return Ok(result.Value);
        if (result.Message is not null) return BadRequest(new { message = result.Message });
        // Keep the existing status-specific result types for callers and direct controller tests.
        return result.Status switch
        {
            SignupOperationStatus.Invalid => BadRequest(result.Value),
            SignupOperationStatus.Conflict => Conflict(result.Value),
            SignupOperationStatus.Unauthorized => Unauthorized(result.Value),
            SignupOperationStatus.Forbidden => StatusCode(StatusCodes.Status403Forbidden, result.Value),
            SignupOperationStatus.Missing => StatusCode(StatusCodes.Status404NotFound, result.Value),
            SignupOperationStatus.Throttled => StatusCode(StatusCodes.Status429TooManyRequests, result.Value),
            _ => throw new InvalidOperationException("Unknown signup outcome."),
        };
    }

    // Whether the signup is late, and whether the junior signup is open, as api/signup/status says
    private async Task<(bool IsLate, bool IsJuniorOpen)> StateAsync(CancellationToken ct)
    {
        var status = await StatusAsync(ct);
        return (status.IsLateSignup, status.IsJuniorSignupOpen);
    }

    private Task<SignupStatusDto> StatusAsync(CancellationToken ct) => statusReader.ReadAsync(ct);

    private async Task<JsonObject?> StoredConfigAsync(string key, CancellationToken ct)
    {
        var definition = await db
            .SignupConfigModules.AsNoTracking()
            .Where(module => module.Key == key)
            .Select(module => module.Definition)
            .SingleOrDefaultAsync(ct);
        return definition == null ? null : SignupFormJson.ParseConfig(definition);
    }

    private async Task<SignupPublicContent.MainConfigValues> MainConfigValuesAsync(CancellationToken ct) =>
        await SignupEngineLoader.MainConfigValuesAsync(db, ticketCatalog, areaFacts, await StatusAsync(ct), ct);

    private static SignupTexts Texts(string? english, string? danish) => new() { English = english, Danish = danish };
}
