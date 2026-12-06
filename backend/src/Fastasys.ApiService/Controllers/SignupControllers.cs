using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Controllers;

// api/signup/submit's request (Infosys: the form fields signup[page][key] and lang). Signup: {page: {key: value}},
// the values as the browser would send them (texts; wear_orders a list). Language: "da" or "en".
public record SignupSubmitRequestDto
{
    [JsonPropertyName("signup")]
    public JsonObject? Signup { get; init; }

    [JsonPropertyName("lang")]
    public string? Language { get; init; }
}

// Infosys's result: the errors and the breakdown lines per page ({page: [...]}), the total and what is paid already
public record SignupSubmitResultDto(JsonObject Errors, JsonObject Categories, decimal Total, int Paid);

// Token: what the signup is confirmed with (Infosys: hash); only when the signup has no errors
public record SignupSubmitResponseDto(SignupSubmitResultDto Result, string? Token);

// A page in the signup's page list (Infosys api/signup/pagelist gave {name: {slug, order}})
public record SignupPageListItemDto(string Key, SignupTexts? Slug, int Order);

// A meal the signup offers food for (Infosys madtider, by meal time): main's serving of a day and meal period with the
// food types on it. The signup may order at most one food type per serving (agreed 2026-12-06).
public record SignupFoodServingDto(
    int Id,
    DateOnly Date,
    MealPeriod MealPeriod,
    TimeOnly StartsAt,
    TimeOnly EndsAt,
    IReadOnlyList<SignupFoodTypeDto> FoodTypes
);

public record SignupFoodTypeDto(int Id, SignupTexts Name, decimal Price, FoodDiet? Diet);

public record SignupActivitiesDto(IReadOnlyList<SignupActivityDto> Activities, IReadOnlyList<SignupRunDto> Runs);

// An activity in the signup (Infosys getActivities). Infosys's max_age isn't sent: the maximum age was dropped
// (2026-10-29).
public record SignupActivityDto(
    int Id,
    ActivityType Type,
    SignupTexts Title,
    SignupTexts Description,
    bool CanSignUp,
    bool IsTimeExclusive,
    // Infosys gm: the activity has game masters (spilledere_per_hold > 0)
    bool HasGameMasters,
    int? MinAge,
    int WordPressId,
    ActivityLanguage PlayerLanguage,
    ActivityLanguage GameMasterLanguage,
    // 0 means no limit
    int MaxSignups,
    int MaxPlayersPerTeam
);

// A time an activity is played (Infosys afvikling, here a schedule), with the convention day it is listed under and the
// number of wishes to play it. Times are UTC.
public record SignupRunDto(int Id, int ActivityId, DateOnly Day, DateTime StartsAt, DateTime EndsAt, int PlayerSignups);

// A wear type in the signup (Infosys getWear). MaxOrder 0 means the signup's default.
public record SignupWearDto(
    int Id,
    SignupTexts Name,
    SignupTexts Description,
    int Position,
    IReadOnlyList<SignupWearPriceDto> Prices,
    int MaxOrder,
    bool IsRequired,
    IReadOnlyList<SignupWearVariantDto> Variants,
    IReadOnlyList<SignupWearImageDto> Images
);

public record SignupWearPriceDto(int ParticipantCategoryId, int Price);

// A variant: its attributes by kind, in Infosys's order (model, design, color, size)
public record SignupWearVariantDto(int Variant, IReadOnlyList<SignupWearAttributeKindDto> Kinds);

public record SignupWearAttributeKindDto(WearAttributeKind Kind, IReadOnlyList<SignupWearAttributeDto> Attributes);

public record SignupWearAttributeDto(int Id, SignupTexts Name, int Position);

// An image of a wear type, read from api/signup/wear-images/{id}: for all of it, and/or for the listed attributes
public record SignupWearImageDto(int Id, bool IsForAll, IReadOnlyList<int> AttributeIds);

/// <summary>
/// The public signup (Infosys SignupApiController, api/signup/*): the form's pages and settings and what can be chosen
/// in it, and submitting a signup. Anyone may read them, also while the signup is closed, so the client can say so. The
/// client's origins are allowed by CORS (SignupClientOptions), and every IP address has a request limit.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[AllowAnonymous]
[EnableCors(SignupClientOptions.CorsPolicy)]
[EnableRateLimiting(SignupClientOptions.ReadRateLimit)]
public class SignupController(
    InfosysDbContext db,
    IOptions<ConventionOptions> convention,
    TimeProvider clock,
    ILogger<SignupController> logger
) : ControllerBase
{
    // Infosys api/signup/pagelist: the pages by their order
    [HttpGet("pages")]
    public async Task<ActionResult<IReadOnlyList<SignupPageListItemDto>>> GetPages(CancellationToken ct)
    {
        var (isLate, isJuniorOpen) = await StateAsync(ct);
        var hidden = SignupPublicContent.HiddenPages(
            await StoredConfigAsync(SignupPublicContent.MainConfigKey, ct),
            isLate,
            isJuniorOpen
        );
        var pages = await db.SignupFormPages.AsNoTracking().ToListAsync(ct);

        return Ok(
            pages
                .Where(page => !hidden.Contains(page.Key))
                .Select(page => (page.Key, Definition: SignupFormJson.ParsePage(page.Definition)))
                .OrderBy(page => page.Definition.Order)
                .ThenBy(page => page.Key, StringComparer.Ordinal)
                .Select(page => new SignupPageListItemDto(page.Key, page.Definition.Slug, page.Definition.Order))
                .ToList()
        );
    }

    // Infosys api/signup/page/:page_id:: the page in Infosys's shape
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

    // Infosys api/signup/configlist: the config modules' keys
    [HttpGet("config")]
    public async Task<ActionResult<IReadOnlyList<string>>> GetConfigList(CancellationToken ct)
    {
        var keys = await db.SignupConfigModules.AsNoTracking().Select(module => module.Key).ToListAsync(ct);
        return Ok(keys.Order(StringComparer.Ordinal).ToList());
    }

    // Infosys api/signup/config/:module:: the module in Infosys's shape; main with the computed values
    [HttpGet("config/{key}")]
    public async Task<ActionResult<JsonObject>> GetConfig(string key, CancellationToken ct)
    {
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

    // Infosys api/signup/food, with main's food model (agreed 2026-12-06): the servings by date and time, with their
    // active food types. A serving without any is left out, like Infosys's meal times of a hidden food type.
    [HttpGet("food")]
    public async Task<ActionResult<IReadOnlyList<SignupFoodServingDto>>> GetFood(CancellationToken ct)
    {
        var servings = await db
            .FoodServings.AsNoTracking()
            .Include(serving => serving.FoodTypes)
            .OrderBy(serving => serving.Date)
            .ThenBy(serving => serving.StartsAt)
            .ThenBy(serving => serving.Id)
            .ToListAsync(ct);

        return Ok(
            servings
                .Select(serving => new SignupFoodServingDto(
                    serving.Id,
                    serving.Date,
                    serving.MealPeriod,
                    serving.StartsAt,
                    serving.EndsAt,
                    serving
                        .FoodTypes.Where(type => type.IsActive)
                        .OrderBy(type => type.Id)
                        .Select(type => new SignupFoodTypeDto(
                            type.Id,
                            Texts(type.NameEnglish, type.Name),
                            type.Price,
                            type.Diet
                        ))
                        .ToList()
                ))
                .Where(serving => serving.FoodTypes.Count > 0)
                .ToList()
        );
    }

    // Infosys api/signup/activities: the activities that aren't hidden or system activities, and their times. A
    // cancelled schedule isn't offered. Infosys's multiblock runs don't exist in Fastasys.
    [HttpGet("activities")]
    public async Task<ActionResult<SignupActivitiesDto>> GetActivities(CancellationToken ct)
    {
        var dayCutoff = SignupPublicContent.NumberOf(
            (await StoredConfigAsync(SignupPublicContent.ActivitiesConfigKey, ct))?["day_cutoff"]
        );

        var activities = await db
            .Activities.AsNoTracking()
            .Where(activity => !activity.IsHidden && activity.Type != ActivityType.System)
            .OrderBy(activity => activity.Id)
            .ToListAsync(ct);
        var titles = activities.ToDictionary(activity => activity.Id, activity => activity.Title);

        var schedules = await db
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
                schedule.StartTime,
                schedule.EndTime,
            })
            .ToListAsync(ct);

        // Infosys counted every wish to play, also an annulled participant's; Fastasys leaves annulled participants out
        // (agreed deviation)
        var playerSignups = await db
            .ScheduleSignups.Where(signup => signup.Role == RunSeatRole.Player && !signup.Participant.IsAnnulled)
            .GroupBy(signup => signup.ScheduleId)
            .Select(group => new { ScheduleId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.ScheduleId, group => group.Count, ct);

        var runs = schedules
            .Select(schedule => new SignupRunDto(
                schedule.Id,
                schedule.ActivityId,
                SignupPublicContent.ConventionDay(schedule.StartTime, dayCutoff),
                DateTime.SpecifyKind(schedule.StartTime, DateTimeKind.Utc),
                DateTime.SpecifyKind(schedule.EndTime, DateTimeKind.Utc),
                playerSignups.GetValueOrDefault(schedule.Id)
            ))
            // Infosys sorted each day's runs by start, end and the activity's Danish title (strcmp)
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
                        activity.MaxPlayersPerTeam
                    ))
                    .ToList(),
                runs
            )
        );
    }

    // Infosys api/signup/wear: every wear type, with its prices per participant category, variants and images
    [HttpGet("wear")]
    public async Task<ActionResult<IReadOnlyList<SignupWearDto>>> GetWear(CancellationToken ct)
    {
        var types = await db
            .WearTypes.AsNoTracking()
            .Include(type => type.Prices)
            .Include(type => type.VariantAttributes)
                .ThenInclude(variant => variant.Attribute)
            .Include(type => type.ImageLinks)
            .AsSplitQuery()
            .OrderBy(type => type.Id)
            .ToListAsync(ct);

        return Ok(types.Select(ToWearDto).ToList());
    }

    // A wear image for the signup. Infosys's images were files in its public uploads folder; Fastasys keeps them behind
    // login, so only the images shown for a wear type can be read here.
    [HttpGet("wear-images/{id:int}")]
    public async Task<IActionResult> GetWearImage(int id, CancellationToken ct)
    {
        var image = await db
            .WearImages.AsNoTracking()
            .Where(image => image.Id == id && db.WearImageLinks.Any(link => link.WearImageId == id))
            .Select(image => new { image.Data, image.ContentType })
            .FirstOrDefaultAsync(ct);
        return image == null ? NotFound(new { message = "Wear image not found" }) : File(image.Data, image.ContentType);
    }

    /// <summary>
    /// Infosys api/signup/submit: a dry run of the signup for a new participant. It returns the errors and the price
    /// breakdown; without errors the signup is stored and its token returned, to confirm it with (step 9d). Infosys
    /// wrote every submit to a file, also one with errors; only a signup without errors is stored here, with a random
    /// token. While the signup is closed, nobody can submit (agreed 2026-12-06). Editing an existing participant's
    /// signup comes with the password (step 9d).
    /// </summary>
    [HttpPost("submit")]
    [EnableRateLimiting(SignupClientOptions.SubmitRateLimit)]
    [RequestSizeLimit(SubmitSizeLimit)]
    public async Task<ActionResult<SignupSubmitResponseDto>> Submit(
        SignupSubmitRequestDto request,
        CancellationToken ct
    )
    {
        if (request.Signup == null || request.Language is not ("da" or "en"))
        {
            return BadRequest(new { message = "A signup needs signup ({page: {key: value}}) and lang (da or en)" });
        }

        var status = await StatusAsync(ct);
        if (!status.IsSignupOpen)
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                new SignupSubmitResponseDto(
                    new SignupSubmitResultDto(
                        new JsonObject
                        {
                            ["confirm"] = new JsonArray { new JsonObject { ["type"] = "signup_closed" } },
                        },
                        [],
                        0,
                        0
                    ),
                    null
                )
            );
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var context = await SignupEngineLoader.LoadAsync(
            db,
            convention.Value,
            status,
            request.Language,
            participantId: null,
            now,
            ct
        );
        var participant = new Participant();
        var outcome = SignupEngine.Apply(request.Signup, context, participant);
        var result = new SignupSubmitResultDto(
            outcome.Errors,
            outcome.Categories,
            outcome.Total,
            participant.AmountPaid
        );
        if (outcome.HasErrors)
        {
            return BadRequest(new SignupSubmitResponseDto(result, null));
        }

        var submission = new SignupSubmission
        {
            Token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(SignupSubmission.TokenLength / 2)),
            Data = request.Signup.ToJsonString(SignupFormJson.Storage),
            Language = request.Language,
            CreatedAt = now,
        };
        db.SignupSubmissions.Add(submission);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Signup submission {SubmissionId} stored", submission.Id);

        return Ok(new SignupSubmitResponseDto(result, submission.Token));
    }

    // A signup is a few kilobytes; the form's longest texts are notes
    public const int SubmitSizeLimit = 256 * 1024;

    public static SignupWearDto ToWearDto(WearType type) =>
        new(
            type.Id,
            Texts(type.NameEnglish, type.NameDanish),
            Texts(type.DescriptionEnglish, type.DescriptionDanish),
            type.Position,
            type.Prices.OrderBy(price => price.Id)
                .Select(price => new SignupWearPriceDto(price.ParticipantCategoryId, price.Price))
                .ToList(),
            type.MaxOrder,
            type.IsRequired,
            type.VariantAttributes.GroupBy(variant => variant.Variant)
                .OrderBy(variant => variant.Key)
                .Select(variant => new SignupWearVariantDto(
                    variant.Key,
                    variant
                        .GroupBy(entry => entry.Attribute.Kind)
                        .OrderBy(kind => kind.Key)
                        .Select(kind => new SignupWearAttributeKindDto(
                            kind.Key,
                            kind.Select(entry => entry.Attribute)
                                .OrderBy(attribute => attribute.Position)
                                .ThenBy(attribute => attribute.Id)
                                .Select(attribute => new SignupWearAttributeDto(
                                    attribute.Id,
                                    Texts(attribute.NameEnglish, attribute.NameDanish),
                                    attribute.Position
                                ))
                                .ToList()
                        ))
                        .ToList()
                ))
                .ToList(),
            type.ImageLinks.GroupBy(link => link.WearImageId)
                .OrderBy(image => image.Key)
                .Select(image => new SignupWearImageDto(
                    image.Key,
                    image.Any(link => link.AttributeId == null),
                    image
                        .Where(link => link.AttributeId != null)
                        .Select(link => link.AttributeId!.Value)
                        .Distinct()
                        .Order()
                        .ToList()
                ))
                .ToList()
        );

    // Whether the signup is late, and whether the junior signup is open, as api/signup/status says
    private async Task<(bool IsLate, bool IsJuniorOpen)> StateAsync(CancellationToken ct)
    {
        var status = await StatusAsync(ct);
        return (status.IsLateSignup, status.IsJuniorSignupOpen);
    }

    private async Task<SignupStatusDto> StatusAsync(CancellationToken ct) =>
        SignupSettingsController.ToStatusDto(
            await SignupSettingsController.IsSwitchedOnAsync(db, ct),
            convention.Value,
            clock.GetUtcNow().UtcDateTime
        );

    private async Task<JsonObject?> StoredConfigAsync(string key, CancellationToken ct)
    {
        var definition = await db
            .SignupConfigModules.AsNoTracking()
            .Where(module => module.Key == key)
            .Select(module => module.Definition)
            .SingleOrDefaultAsync(ct);
        return definition == null ? null : SignupFormJson.ParseConfig(definition);
    }

    // The values Infosys's getConfig('main') looked up. Infosys's counts included annulled participants; Fastasys leaves
    // them out (agreed deviation).
    private async Task<SignupPublicContent.MainConfigValues> MainConfigValuesAsync(CancellationToken ct)
    {
        var options = convention.Value;
        var status = await StatusAsync(ct);

        var organizerAreas = await db
            .OrganizerAreas.AsNoTracking()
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
        // Infosys: the titles of the board games and scenarios (type braet or rolle), hidden ones too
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
            SignupEnd = options.SignupEnd,
            PayByDay = options.PayByDay,
            ConventionStart = options.Start,
            // Infosys: open from con.juniorsignup; Fastasys's junior signup also needs the signup to be open
            IsJuniorSignupOpen = status.IsJuniorSignupOpen,
            JuniorSignupStart = options.JuniorSignupStart,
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
            // Infosys counted the participants' tickets of the type named "Fastavalbussen"
            BusTicketCount = await db.ParticipantTickets.CountAsync(
                ticket => ticket.TicketType.Kind == TicketKind.Bus && !ticket.Participant.IsAnnulled,
                ct
            ),
            // Infosys used the type named "Bankoverførselsgebyr" when there was exactly one
            BankFee = bankFees.Count == 1 ? bankFees[0] : null,
        };
    }

    private static SignupTexts Texts(string? english, string? danish) => new() { English = english, Danish = danish };
}
