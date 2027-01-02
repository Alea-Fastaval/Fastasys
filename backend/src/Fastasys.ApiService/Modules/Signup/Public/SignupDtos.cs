using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Signup.Forms;

namespace Fastasys.ApiService.Modules.Signup.Public;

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

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AccessSession { get; init; }
}

// The previous system's result: the errors and the breakdown lines per page ({page: [...]}), the total and what is paid already
public record SignupSubmitResultDto(JsonObject Errors, JsonObject Categories, decimal Total, int Paid,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? JuniorAdmission = null);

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
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool PaymentSimulation = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool ConfirmationQueued = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RegistrationLink = null
);

// api/signup/load's request (the previous system: id and pass): the participant's number or e-mail address, and their password
public record SignupLoadRequestDto
{
    [JsonPropertyName("id")]
    public JsonNode? Id { get; init; }

    [JsonPropertyName("password")]
    public string? Password { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AccessSession { get; init; }
}

// The participant's number (the previous system put it in the signup, as they may have used their e-mail address), their signup
// as the form's values ({key: value}), what couldn't be loaded (B13: the previous system made those errors), and the errors that
// refuse the load
public record SignupLoadResponseDto(
    int? Id,
    JsonObject Signup,
    JsonArray Warnings,
    JsonArray Errors,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? QuoteAccess = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PaymentLink = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<SignupRetainedFoodDto>? RetainedFood = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<int>? AssignedJuniorGroupIds = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RegistrationLink = null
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

public record SignupFoodTypeDto(int Id, SignupTexts Name, decimal Price, FoodDiet? Diet, SignupTexts? Description = null);

public record SignupRetainedFoodDto(int FoodTypeId, DateOnly Date, MealPeriod? MealPeriod, SignupTexts Name, int Quantity, decimal UnitPrice);

public record SignupActivitiesDto(IReadOnlyList<SignupActivityDto> Activities, IReadOnlyList<SignupRunDto> Runs,
    IReadOnlyList<SignupJuniorGroupDto> JuniorGroups);

// The named Junior game is selected once per convention day. Candidate windows are only for
// availability/conflicts with ordinary activities; no physical run ID or AM/PM choice is exposed.
public record SignupJuniorGroupDto(int Id, int ActivityId, DateOnly Day, int PlayerSignups, int MaxPlayerWishes,
    IReadOnlyList<SignupRunBlockDto> CandidateWindows, bool CapacityDerived = false);

// An activity in the signup (the previous system getActivities), with inclusive optional age limits.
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
    SignupTexts ContentWarnings,
    int? MaxAge = null
);

// A time an activity is played (the previous system afvikling, here a schedule), with the convention day it is listed under and the
// number of wishes to play it. Times are UTC.
public record SignupRunDto(int Id, int ActivityId, DateOnly Day, DateTime StartsAt, DateTime EndsAt, int PlayerSignups,
    IReadOnlyList<SignupRunBlockDto>? AdditionalBlocks = null);

public record SignupRunBlockDto(DateTime StartsAt, DateTime EndsAt);
