using System.Globalization;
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

// api/signup/submit's request (the previous system: the form fields signup[page][key] and lang). Signup: {page: {key: value}},
// the values as the browser would send them (texts; wear_orders a list). Language: "da" or "en". Info: the participant
// who edits their signup; none for a new participant.
public record SignupSubmitRequestDto
{
    [JsonPropertyName("signup")]
    public JsonObject? Signup { get; init; }

    [JsonPropertyName("lang")]
    public string? Language { get; init; }

    [JsonPropertyName("info")]
    public SignupInfoDto? Info { get; init; }
}

// A price-only estimate never returns a review token, validation details, or the participant's signup data.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record SignupQuoteRequestDto(JsonObject? Signup, string? Lang, string? QuoteAccess);

public record SignupQuoteDto(decimal? Total, int? Paid, string? State = null);

// A participant's number and password (the previous system: info {id, pass}). In a response the password is only there for a new
// participant, the one time it is shown.
public record SignupInfoDto
{
    [JsonPropertyName("id")]
    public int? Id { get; init; }

    [JsonPropertyName("password")]
    public string? Password { get; init; }
}

// The previous system's result: the errors and the breakdown lines per page ({page: [...]}), the total and what is paid already
public record SignupSubmitResultDto(JsonObject Errors, JsonObject Categories, decimal Total, int Paid);

// Token: what the signup is confirmed with (the previous system: hash); only when the signup has no errors
public record SignupSubmitResponseDto(SignupSubmitResultDto Result, string? Token);

// api/signup/confirm's request (the previous system: hash, lang and info): the token from submit, and the participant's number and
// password when they edit their signup
public record SignupConfirmRequestDto
{
    [JsonPropertyName("token")]
    public string? Token { get; init; }

    [JsonPropertyName("info")]
    public SignupInfoDto? Info { get; init; }
}

// Info: the participant's number, and a new participant's password (only here, once)
public record SignupConfirmResponseDto(
    SignupSubmitResultDto Result,
    SignupInfoDto? Info,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PaymentLink = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool PaymentSimulation = false
);

// api/signup/load's request (the previous system: id and pass): the participant's number or e-mail address, and their password
public record SignupLoadRequestDto
{
    [JsonPropertyName("id")]
    public JsonNode? Id { get; init; }

    [JsonPropertyName("password")]
    public string? Password { get; init; }
}

// The participant's number (the previous system put it in the signup, as they may have used their e-mail address), their signup
// as the form's values ({key: value}), what couldn't be loaded (B13: the previous system made those errors), and the errors that
// refuse the load
public record SignupLoadResponseDto(
    int? Id,
    JsonObject Signup,
    JsonArray Warnings,
    JsonArray Errors,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? QuoteAccess = null
);

// A page in the signup's page list (the previous system api/signup/pagelist gave {name: {slug, order}})
public record SignupPageListItemDto(string Key, SignupTexts? Slug, int Order);

// A meal the signup offers food for (the previous system madtider, by meal time): main's serving of a day and meal period with the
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

// An activity in the signup (the previous system getActivities). The previous system's max_age isn't sent: the maximum age was dropped
// (2026-10-29).
public record SignupActivityDto(
    int Id,
    ActivityType Type,
    SignupTexts Title,
    SignupTexts Description,
    bool CanSignUp,
    bool IsTimeExclusive,
    // The previous system gm: the activity has game masters (spilledere_per_hold > 0)
    bool HasGameMasters,
    int? MinAge,
    int WordPressId,
    ActivityLanguage PlayerLanguage,
    ActivityLanguage GameMasterLanguage,
    // 0 means no limit
    int MaxSignups,
    int MaxPlayersPerTeam,
    SignupTexts ContentWarnings
);

// A time an activity is played (the previous system afvikling, here a schedule), with the convention day it is listed under and the
// number of wishes to play it. Times are UTC.
public record SignupRunDto(int Id, int ActivityId, DateOnly Day, DateTime StartsAt, DateTime EndsAt, int PlayerSignups,
    IReadOnlyList<SignupRunBlockDto>? AdditionalBlocks = null);

public record SignupRunBlockDto(DateTime StartsAt, DateTime EndsAt);

// A wear type in the signup (the previous system getWear). MaxOrder 0 means the signup's default.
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

// A variant: its attributes by kind, in the previous system's order (model, design, color, size)
public record SignupWearVariantDto(int Variant, IReadOnlyList<SignupWearAttributeKindDto> Kinds);

public record SignupWearAttributeKindDto(WearAttributeKind Kind, IReadOnlyList<SignupWearAttributeDto> Attributes);

public record SignupWearAttributeDto(int Id, SignupTexts Name, int Position);

// An image of a wear type, read from api/signup/wear-images/{id}: for all of it, and/or for the listed attributes
public record SignupWearImageDto(int Id, bool IsForAll, IReadOnlyList<int> AttributeIds);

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
    FastasysDbContext db,
    IOptions<ConventionOptions> convention,
    TimeProvider clock,
    SignupPasswordGuard passwordGuard,
    ILogger<SignupController> logger,
    IOptions<SignupConfirmationMailOptions>? confirmationMail = null,
    SignupQuoteAccess? quoteAccess = null,
    PublicPaymentLinks? paymentLinks = null
) : ControllerBase
{
    // The previous system api/signup/pagelist: the pages by their order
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
        var keys = await db.SignupConfigModules.AsNoTracking().Select(module => module.Key).ToListAsync(ct);
        return Ok(keys.Order(StringComparer.Ordinal).ToList());
    }

    // The previous system api/signup/config/:module:: the module in the previous system's shape; main with the computed values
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

    // The previous system api/signup/food, with main's food model (agreed 2026-12-06): the servings by date and time, with their
    // active food types. A serving without any is left out, like the previous system's meal times of a hidden food type.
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

    // The previous system api/signup/activities: the activities that aren't hidden or system activities, and their times. A
    // cancelled schedule isn't offered. Continuations stay on the same selectable occurrence.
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
                AdditionalBlocks = schedule.AdditionalBlocks.OrderBy(block => block.StartTime)
                    .Select(block => new SignupRunBlockDto(block.StartTime, block.EndTime)).ToList(),
            })
            .ToListAsync(ct);

        // The previous system counted every wish to play, also an annulled participant's; Fastasys leaves annulled participants out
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
                playerSignups.GetValueOrDefault(schedule.Id),
                schedule.AdditionalBlocks
            ))
            // The previous system sorted each day's runs by start, end and the activity's Danish title (strcmp)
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
                        Texts(activity.ContentWarningsEnglish, activity.ContentWarningsDanish)
                    ))
                    .ToList(),
                runs
            )
        );
    }

    // The previous system api/signup/wear: every wear type, with its prices per participant category, variants and images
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

    // A wear image for the signup. The previous system's images were files in its public uploads folder; Fastasys keeps them behind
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

    [HttpPost("quote")]
    [EnableRateLimiting(SignupClientOptions.QuoteRateLimit)]
    [RequestSizeLimit(SubmitSizeLimit)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<SignupQuoteDto>> Quote(SignupQuoteRequestDto request, CancellationToken ct)
    {
        if (request.Signup == null || request.Lang is not ("da" or "en"))
            return BadRequest(new SignupQuoteDto(null, null, "invalid"));

        var status = await StatusAsync(ct);
        if (!status.IsSignupOpen)
            return StatusCode(StatusCodes.Status403Forbidden, new SignupQuoteDto(null, null, "signup_closed"));

        Participant? participant = null;
        if (request.QuoteAccess is { } access)
        {
            if (quoteAccess?.Read(access) is { } ticket)
            {
                participant = await SignupPrefill
                    .WithSignup(db.Participants.AsNoTracking())
                    .SingleOrDefaultAsync(p => p.Id == ticket.ParticipantId, ct);
                if (participant != null && !quoteAccess.Matches(ticket, participant))
                    participant = null;
            }

            // Do not distinguish a malformed token, an expired one, or a participant who no longer has access.
            if (participant == null)
                return Unauthorized(new SignupQuoteDto(null, null, "quote_access_expired"));
        }

        var outcome = await EvaluateSignupAsync(
            request.Signup,
            request.Lang,
            status,
            participant,
            clock.GetUtcNow().UtcDateTime,
            ct
        );
        return Ok(
            outcome.HasErrors
                ? new SignupQuoteDto(null, null, "incomplete")
                : new SignupQuoteDto(outcome.Result.Total, outcome.Result.Paid)
        );
    }

    /// <summary>
    /// The previous system api/signup/submit: a dry run of the signup, for a new participant or (with info) one who edits their
    /// signup. It returns the errors and the price breakdown; without errors the signup is stored and its token returned,
    /// to confirm it with. The previous system wrote every submit to a file, also one with errors; only a signup without errors is
    /// stored here, with a random token. While the signup is closed, nobody can submit (agreed 2026-12-06). The previous system's
    /// edit took the participant's number without the password; the password is checked here, since the dry run shows
    /// the participant's own tickets and prices.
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
            return Refused(StatusCodes.Status403Forbidden, "signup_closed", token: null);
        }

        var now = clock.GetUtcNow().UtcDateTime;
        Participant? participant = null;
        if (request.Info != null)
        {
            var (refusal, refusalStatus, found) = await CheckPasswordAsync(request.Info, now, ct);
            if (found == null)
            {
                return Refused(refusalStatus, refusal!, token: null);
            }

            // An untracked copy: evaluating the form must not alter any stored participant.
            participant = await SignupPrefill
                .WithSignup(db.Participants.AsNoTracking())
                .SingleAsync(p => p.Id == found.Id, ct);
        }

        var (result, hasErrors) = await EvaluateSignupAsync(
            request.Signup,
            request.Language,
            status,
            participant,
            now,
            ct
        );
        if (hasErrors)
        {
            return BadRequest(new SignupSubmitResponseDto(result, null));
        }

        var submission = new SignupSubmission
        {
            Token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(SignupSubmission.TokenLength / 2)),
            Data = request.Signup.ToJsonString(SignupFormJson.Storage),
            ReviewedTotal = result.Total,
            ReviewedPaid = result.Paid,
            Language = request.Language,
            ParticipantId = participant?.Id,
            CreatedAt = now,
        };
        db.SignupSubmissions.Add(submission);
        await db.SaveChangesAsync(ct);
        logger.LogInformation(
            "Signup submission {SubmissionId} stored for participant {ParticipantId}",
            submission.Id,
            submission.ParticipantId
        );

        return Ok(new SignupSubmitResponseDto(result, submission.Token));
    }

    /// <summary>
    /// The previous system api/signup/confirm: applies a submitted signup, to a new participant or (with info) the participant who
    /// submitted their edit, and returns the participant's number and a new participant's password. It runs the signup
    /// again, since things may have changed since the submit, and writes everything in one transaction or nothing (B1:
    /// The previous system wrote as it went and left an empty participant behind on errors). A token is confirmed once (agreed
    /// 2026-12-07; the previous system made a second participant). Can optionally record a held, non-sendable mail intent.
    /// </summary>
    [HttpPost("confirm")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [EnableRateLimiting(SignupClientOptions.SubmitRateLimit)]
    public async Task<ActionResult<SignupConfirmResponseDto>> Confirm(
        SignupConfirmRequestDto request,
        CancellationToken ct
    )
    {
        if (string.IsNullOrEmpty(request.Token))
        {
            return BadRequest(new { message = "A confirm needs the token from submit" });
        }

        var status = await StatusAsync(ct);
        if (!status.IsSignupOpen)
        {
            return ConfirmRefused(StatusCodes.Status403Forbidden, "signup_closed");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        if (request.Info != null)
        {
            var (refusal, refusalStatus, found) = await CheckPasswordAsync(request.Info, now, ct);
            if (found == null)
            {
                return ConfirmRefused(refusalStatus, refusal!);
            }
        }

        await using var transaction = db.Database.IsNpgsql() ? await db.Database.BeginTransactionAsync(ct) : null;

        // Two confirms of the same token wait for each other here, so only one of them confirms it
        if (db.Database.IsNpgsql())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM signup_submissions WHERE \"Token\" = {request.Token} FOR UPDATE",
                ct
            );
        }
        var submission = await db.SignupSubmissions.SingleOrDefaultAsync(s => s.Token == request.Token, ct);
        if (submission == null)
        {
            return ConfirmRefused(StatusCodes.Status404NotFound, "unknown_token");
        }
        if (submission.ConfirmedAt != null)
        {
            return ConfirmRefused(StatusCodes.Status409Conflict, "already_confirmed");
        }

        // A new participant's signup is confirmed without info, an edit with the participant who submitted it
        if (submission.ParticipantId != request.Info?.Id)
        {
            return ConfirmRefused(StatusCodes.Status400BadRequest, "wrong_info");
        }

        var signup = JsonNode.Parse(submission.Data)!.AsObject();

        // Cancelling a schedule takes the same lock, so the runs read below stay as they are until the commit
        await ScheduleWriteLock.LockAsync(db, ScheduleIdsOf(signup), ct);

        var isEdit = submission.ParticipantId != null;
        var participant = isEdit
            ? await SignupPrefill.WithSignup(db.Participants).SingleAsync(p => p.Id == submission.ParticipantId, ct)
            : new Participant();
        var context = await SignupEngineLoader.LoadAsync(
            db,
            status,
            submission.Language,
            isEdit ? participant.Id : null,
            now,
            ct
        );
        if (isEdit)
        {
            context = SignupPrefill.ForEdit(context, participant);
        }

        var outcome = SignupEngine.Apply(signup, context, participant);
        var result = new SignupSubmitResultDto(
            outcome.Errors,
            outcome.Categories,
            outcome.Total,
            participant.AmountPaid
        );
        if (outcome.HasErrors)
        {
            // Nothing is written: the transaction is rolled back and the changed participant isn't saved
            return BadRequest(new SignupConfirmResponseDto(result, null));
        }

        var reviewError =
            submission.ReviewedTotal == null || submission.ReviewedPaid == null ? "review_required"
            : submission.ReviewedTotal != result.Total || submission.ReviewedPaid != result.Paid ? "price_changed"
            : null;
        if (reviewError != null)
        {
            // Do not consume the token, change the recorded quote, or write any participant data. The client
            // must submit a fresh review and show it to the participant before an explicit confirmation.
            var errors = new JsonObject { ["confirm"] = new JsonArray { new JsonObject { ["type"] = reviewError } } };
            return Conflict(new SignupConfirmResponseDto(result with { Errors = errors }, null));
        }

        string? password = null;
        if (!isEdit)
        {
            password = ParticipantPasswords.Renew(participant);
            participant.CreatedAt = now;
            await InsertAsync(participant, ct);
        }

        SignupConfirmation.Apply(db, participant, outcome, context, now);
        submission.ConfirmedAt = now;
        submission.ParticipantId = participant.Id;
        SignupConfirmationMail.Stage(
            db,
            confirmationMail?.Value,
            submission,
            participant,
            outcome.Plan,
            context,
            isEdit
        );
        await db.SaveChangesAsync(ct);
        if (transaction != null)
        {
            await transaction.CommitAsync(ct);
        }

        logger.LogInformation(
            "Signup submission {SubmissionId} confirmed for participant {ParticipantId} ({Kind})",
            submission.Id,
            participant.Id,
            isEdit ? "edit" : "new"
        );

        // Do not issue a payment preview for Junior or reserve tickets. No payment link is issued by default or
        // outside an explicitly enabled development environment, and no real payment can be made from it.
        var preparedTicketIds = outcome.Plan.TicketTypeIds.Concat(outcome.Plan.KeptTicketTypeIds).ToHashSet();
        var hasJuniorTicket = context
            .Tickets.Concat(context.OwnTickets)
            .Any(ticket =>
                preparedTicketIds.Contains(ticket.Id) && ticket.Kind is TicketKind.Junior or TicketKind.JuniorReserve
            );
        var paymentLink =
            !hasJuniorTicket && result.Total > result.Paid ? paymentLinks?.Issue(participant, submission) : null;
        return Ok(
            new SignupConfirmResponseDto(
                result,
                new SignupInfoDto { Id = participant.Id, Password = password },
                paymentLink,
                paymentLink != null && paymentLinks?.IsSimulationEnabled == true
            )
        );
    }

    /// <summary>
    /// The previous system api/signup/load: the participant's signup as the form's values, to fill in the form for an edit, found
    /// by their number or e-mail address and password. It works while the signup is closed too (it only reads). B13:
    /// what can't be loaded is a warning, not an error. The previous system compared the password loosely in plain text, with no
    /// limit (S1).
    /// </summary>
    [HttpPost("load")]
    [EnableRateLimiting(SignupClientOptions.SubmitRateLimit)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<SignupLoadResponseDto>> Load(SignupLoadRequestDto request, CancellationToken ct)
    {
        var id = SignupEngine.TextOf(request.Id)?.Trim();
        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(request.Password))
        {
            return BadRequest(new { message = "A load needs id (the participant's number or e-mail) and password" });
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var address = ClientAddress();
        if (passwordGuard.IsBlocked(address))
        {
            return LoadRefused(StatusCodes.Status429TooManyRequests, "too_many_attempts");
        }

        // The previous system: by number, else by e-mail address (MySQL compared it without case)
        List<Participant> candidates;
        if (int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            candidates = await db.Participants.Where(p => p.Id == number).ToListAsync(ct);
        }
        else
        {
            var email = id.ToLowerInvariant();
            candidates = await db
                .Participants.Where(p => p.Email.ToLower() == email)
                .OrderBy(p => p.Id)
                .ToListAsync(ct);
        }

        var (check, found) = ParticipantPasswords.Verify(candidates, request.Password, now);
        await db.SaveChangesAsync(ct);
        if (found == null)
        {
            if (check == ParticipantPasswords.Check.Locked)
            {
                return LoadRefused(StatusCodes.Status400BadRequest, "password_locked");
            }
            passwordGuard.CountWrong(address);
            return LoadRefused(StatusCodes.Status400BadRequest, "wrong_info");
        }

        var participant = await SignupPrefill
            .WithSignup(db.Participants.AsNoTracking())
            .SingleAsync(p => p.Id == found.Id, ct);
        // The previous system counted the priorities of the English texts
        var context = await SignupEngineLoader.LoadAsync(
            db,
            await StatusAsync(ct),
            "en",
            participant.Id,
            now,
            ct
        );
        var prefill = SignupPrefill.Build(participant, context);
        logger.LogInformation("Signup of participant {ParticipantId} loaded", participant.Id);

        return Ok(
            new SignupLoadResponseDto(
                participant.Id,
                prefill.Signup,
                prefill.Warnings,
                [],
                quoteAccess?.Issue(participant)
            )
        );
    }

    // Share submit's full form and price evaluation, without its password attempt or submission writes.
    private async Task<(SignupSubmitResultDto Result, bool HasErrors)> EvaluateSignupAsync(
        JsonObject signup,
        string language,
        SignupStatusDto status,
        Participant? existing,
        DateTime now,
        CancellationToken ct
    )
    {
        var context = await SignupEngineLoader.LoadAsync(db, status, language, existing?.Id, now, ct);
        if (existing != null)
            context = SignupPrefill.ForEdit(context, existing);

        var participant = existing ?? new Participant();
        var outcome = SignupEngine.Apply(signup, context, participant);
        return (
            new SignupSubmitResultDto(outcome.Errors, outcome.Categories, outcome.Total, participant.AmountPaid),
            outcome.HasErrors
        );
    }

    // A signup is a few kilobytes; the form's longest texts are notes
    public const int SubmitSizeLimit = 256 * 1024;

    // Checks the password of the participant with the number in info. Refusal and its status when it isn't theirs.
    private async Task<(string? Refusal, int Status, Participant? Participant)> CheckPasswordAsync(
        SignupInfoDto info,
        DateTime now,
        CancellationToken ct
    )
    {
        var address = ClientAddress();
        if (passwordGuard.IsBlocked(address))
        {
            return ("too_many_attempts", StatusCodes.Status429TooManyRequests, null);
        }

        var candidates = info.Id is { } id ? await db.Participants.Where(p => p.Id == id).ToListAsync(ct) : [];
        var (check, found) = ParticipantPasswords.Verify(candidates, info.Password, now);
        await db.SaveChangesAsync(ct);
        if (found != null)
        {
            return (null, StatusCodes.Status200OK, found);
        }
        if (check == ParticipantPasswords.Check.Locked)
        {
            return ("password_locked", StatusCodes.Status400BadRequest, null);
        }
        passwordGuard.CountWrong(address);
        logger.LogInformation("Wrong signup password for participant {ParticipantId}", info.Id);
        return ("wrong_info", StatusCodes.Status400BadRequest, null);
    }

    private string ClientAddress() => HttpContext is { } http ? SignupClientAccess.PartitionKey(http) : "unknown";

    // A new participant gets the lowest free number (the previous system setInsertId); two at the same time may pick the same one,
    // so the second tries again (as ParticipantsController.Create)
    private async Task InsertAsync(Participant participant, CancellationToken ct)
    {
        const int attempts = 3;
        for (var attempt = 1; ; attempt++)
        {
            var usedIds = await db.Participants.Select(p => p.Id).ToListAsync(ct);
            participant.Id = ParticipantRules.LowestFreeId(usedIds);
            db.Participants.Add(participant);
            try
            {
                await db.SaveChangesAsync(ct);
                return;
            }
            catch (DbUpdateException) when (attempt < attempts)
            {
                db.Entry(participant).State = EntityState.Detached;
            }
        }
    }

    // The runs a signup wishes (activity:<schedule id>), to lock before they are read
    private static IEnumerable<int> ScheduleIdsOf(JsonObject signup) =>
        signup
            .Select(page => page.Value)
            .OfType<JsonObject>()
            .SelectMany(page => page.Select(entry => entry.Key))
            .Where(key => key.StartsWith("activity:", StringComparison.Ordinal))
            .Select(key =>
                int.TryParse(key["activity:".Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                    ? id
                    : 0
            )
            .Where(id => id > 0);

    private ObjectResult Refused(int status, string type, string? token) =>
        StatusCode(status, new SignupSubmitResponseDto(ErrorResult(type), token));

    private ObjectResult ConfirmRefused(int status, string type) =>
        StatusCode(status, new SignupConfirmResponseDto(ErrorResult(type), null));

    private ObjectResult LoadRefused(int status, string type) =>
        StatusCode(
            status,
            new SignupLoadResponseDto(null, [], [], new JsonArray { new JsonObject { ["type"] = type } })
        );

    // The previous system put the signup's own errors (wrong_info, database) on the confirm page
    private static SignupSubmitResultDto ErrorResult(string type) =>
        new(new JsonObject { ["confirm"] = new JsonArray { new JsonObject { ["type"] = type } } }, [], 0, 0);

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

    private async Task<SignupStatusDto> StatusAsync(CancellationToken ct)
    {
        var settings = await ConventionOptions.ReadSettingsAsync(db, ct);
        return SignupSettingsController.ToStatusDto(settings, convention.Value, clock.GetUtcNow().UtcDateTime);
    }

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
        await SignupEngineLoader.MainConfigValuesAsync(db, await StatusAsync(ct), ct);

    private static SignupTexts Texts(string? english, string? danish) => new() { English = english, Danish = danish };
}
