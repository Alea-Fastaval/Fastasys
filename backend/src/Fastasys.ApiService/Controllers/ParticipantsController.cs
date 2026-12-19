using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Controllers;

// The previous system deltager/visalle: the id and "fornavn efternavn" of every participant
public record ParticipantSummaryDto(int Id, string Name);

// The previous system deltager/visdeltager/:id:. Details is null for users who may only view participants: the previous system hides
// everything below the personal info, the notes included, from its Read-only roles. There are two exceptions:
// - The Pris breakdown box (Price) is shown to everyone who can open the page.
// - The activity and hero force boxes below the notes (Programme) are shown to the previous system's "Read-only activity" role,
//   read-only. In Fastasys, that is a user who may view participants and activities (agreed 2026-11-18).
public record ParticipantDto(
    int Id,
    string FirstName,
    string LastName,
    string Nickname,
    string Email,
    string PhoneNumber,
    string AddressLine1,
    string AddressLine2,
    string ZipCode,
    string City,
    string CountryCode,
    string CountryName,
    DateOnly? BirthDate,
    // Under 18 on the convention's first day (see ParticipantRules.IsUnder18); false while Convention:Start isn't set
    bool IsUnder18,
    string Pronouns,
    PreferredLanguage PreferredLanguage,
    int CategoryId,
    string CategoryName,
    int AmountPaid,
    // "Afregnet ved check-in" (Participant.CheckInBalance): null until checked in. The Pris box shows "Forudbetalt" as
    // AmountPaid - CheckInBalance, what was paid before check-in (agreed 2026-12-08).
    int? CheckInBalance,
    // The previous system "Vis forrige" / "Vis næste": the participant with the nearest lower / higher id
    int? PreviousId,
    int? NextId,
    bool CanEdit,
    // The Pris breakdown box (see ParticipantPriceDto)
    ParticipantPriceDto Price,
    // The boxes below the notes. null for users who may neither edit participants nor view activities.
    ParticipantProgrammeDto? Programme,
    ParticipantDetailsDto? Details,
    bool HasAuditedPayments = false
);

// The two rows of boxes below the notes on the previous system participant page (visdeltager.phtml, .middleboxes): Aktiviteter
// next to Heltestyrke, Opgaver, and Aktivitetstilmeldinger next to Heltestyrken, Tilmeldinger. The previous system shows or hides
// them together: to everyone but its Read-only role, and not in "Betalings mode".
public record ParticipantProgrammeDto(
    // The Aktiviteter box: the participant's seats on runs and, for board game designers, their designer rows
    IReadOnlyList<ParticipantActivityDto> Activities,
    // The Aktivitetstilmeldinger box: the participant's signup wishes, by the schedule's start
    IReadOnlyList<ParticipantActivitySignupDto> ActivitySignups,
    // The Heltestyrke, Opgaver box. null until the hero force is ported (see ParticipantHeroTaskDto).
    IReadOnlyList<ParticipantHeroTaskDto>? HeroTasks,
    // The Heltestyrken, Tilmeldinger box: when the participant can help the hero force (see ParticipantHeroSignupDto)
    IReadOnlyList<ParticipantHeroSignupDto> HeroSignups
);

// One row of the Heltestyrke, Opgaver box (visdeltager.phtml, .gdsbox): the hero force shifts the participant was put
// on, "{Name} ({ParticipantCount} / {Capacity})" in bold and "Onsdag 10:00 -> Onsdag 14:00".
// To fill it when the hero force is ported (Deltagere::getGDSVagter):
// - The rows are the participant's deltagere_gdsvagter rows, ordered by gdsvagter.start
//   (DeltagereGDSVagter::getDeltagerVagter).
// - Name is gds.navn of the shift's task (GDSVagter::getGDSName).
// - ParticipantCount is the number of participants on the shift (GDSVagter::getParticipantCount), Capacity is
//   gdsvagter.antal_personer.
// - Start and End are gdsvagter.start and slut (UTC instants; the box shows them in Copenhagen time).
// The previous system's "Ret/slet" link (deltager/updategds) is hidden from its Read-only roles.
public record ParticipantHeroTaskDto(string Name, int ParticipantCount, int Capacity, DateTime Start, DateTime End);

// One row of the Heltestyrken, Tilmeldinger box (visdeltager.phtml, .gdsbox): when the participant said they can help,
// the category in bold (gdscategories.name_da) and the period, e.g. "Onsdag 7-12" (Deltagere::getGDSTilmeldinger).
// - The rows are the participant's availability by day and time (HeroAvailabilityRules.Order); the previous system listed them in
//   its primary key's text order, "12-17" before "7-12" (changed 2026-11-26).
// - Category is null for any category (the previous system category 0, which the signup saves); the box shows "Alle". The previous system
//   showed no name for it (fixed 2026-11-26).
// - the previous system shows the day's Danish name and the hours (DeltagereGDSTilmeldinger::getMeaningfulPeriod with
//   danishDayNames): Date is the day and Hours is "7-12".
// The box's "Ret/slet" link (deltager/updategdstilmeldinger) goes to the edit page, for hero_force_participant_edit.
public record ParticipantHeroSignupDto(string? Category, DateOnly Date, string Hours);

// The Pris breakdown box of the previous system participant page (visdeltager.phtml, #prisbreakdown), in DKK. The previous system
// counted whole kroner; Fastasys food prices may have øre, so the amounts do too (agreed 2026-12-05). The previous system shows
// the box to its Read-only roles and in "Betalings mode" too, unlike the other boxes.
// The box shows each field below on its own line, then:
// - "Pris for tilmelding (inklusiv ændringer fra Fastasys)" = SignupTotal (the previous label: "fra tilmeldingssystemet")
// - "Forudbetalt" = AmountPaid - CheckInBalance (what was paid before check-in; agreed 2026-12-08). The previous system showed
//   betalt_beloeb, which check-in sets to the check-in total.
// - "Difference for tilmelding" = SignupTotal - Forudbetalt
// - "Pris for ikke tildelte aktiviteter" = SignedUpActivities - AssignedActivities
// - "Total pris ved check-ind" = CheckInTotal (the previous system: "chek-ind")
// - "Difference ved check-ind (CheckInTotal - Forudbetalt):" = CheckInTotal - Forudbetalt
//
// The fields are Deltagere::calc*, ported in PriceRules and loaded by ParticipantPrices:
// - OriginalPrice, "Oprindelig pris fra tilmelding": deltagere.original_price, the total the signup calculated and
//   stored when it was confirmed (step 9d). It is not part of the totals. It is 0 for a participant who never
//   confirmed a signup, as the previous system showed it (the user, 2026-12-07).
// - Entry, "Indgang + overnatning" (calcEntry): the entrance and sleeping tickets.
// - Food, "Mad" (calcFood): the food orders' portions, with free meals for Økonomisk støtte (PriceRules.Food).
// - Wear, "Wear" (calcWear): UnitPrice × Amount over the wear orders (see ParticipantWearOrderDto).
// - SignedUpActivities, "Aktiviteter" (calcActivities(true)): Activity.Price over the participant's signup wishes
//   to play. Every wish counts, so wishing two runs of a paid activity counts its price twice.
// - AssignedActivities (calcActivities(false)): Activity.Price over the spots of the Aktiviteter box with Role
//   Player, a Brætspilsdesigner's automatic spots included (Deltagere::getPladser, see ParticipantSpots).
// - Neither counts wishes or spots on a cancelled schedule (the user, 2026-12-05; the previous system has no cancellation).
// - Other, "Andet (fest, gebyrer, etc)" (calcOtherStuff): the tickets of kind Other: party, fees, "Rig onkel",
//   mattress and the like.
// - Alea, "Alea" (calcAlea): the Alea membership tickets.
// The previous system's totals also add 300 for each of rig_onkel and hemmelig_onkel (calcRichBastard), with no line in the box.
// Those admin-only columns are not ported; new signups buy "Rig onkel" tickets instead, which are in Other.
public record ParticipantPriceDto(
    decimal OriginalPrice,
    decimal Entry,
    decimal Food,
    decimal Wear,
    decimal SignedUpActivities,
    decimal AssignedActivities,
    decimal Other,
    decimal Alea)
{
    // Deltagere::calcSignupTotal: the price of what the participant signed up for, with activities from their signup
    // wishes. The previous system's online payment and debtor list use it.
    public decimal SignupTotal => Entry + Food + SignedUpActivities + Wear + Alea + Other;

    // Deltagere::calcRealTotal: the same with activities from the seats they were given. The previous system's check-in settles
    // the participant's balance against it.
    public decimal CheckInTotal => Entry + Food + AssignedActivities + Wear + Alea + Other;
}

public record ParticipantDetailsDto(
    int? OrganizerAreaId,
    string? OrganizerAreaName,
    bool IsAuthorOrDesigner,
    int? GameActivityId,
    string? GameActivityTitle,
    int ExtraVouchers,
    IReadOnlyList<ParticipantLanguage> ActivityLanguages,
    IReadOnlyList<SleepingArea> SleepingAreas,
    int DesiredHeroTasks,
    int DesiredActivities,
    bool SuperGameMaster,
    int? MaxGameMasterRuns,
    bool JuniorGameMaster,
    bool SuperRulesGuide,
    int? MaxRulesGuideGames,
    bool SuperHero,
    bool SetupHelpMonday,
    bool SetupHelpTuesday,
    bool FinancialSupport,
    bool IsAnnulled,
    bool IsActivityLocked,
    DateTime SignedUpAt,
    // "Tilmeldt" in red: the latest signup came after the signup end (see ParticipantRules.IsLateSignup); false while
    // Convention:SignupEnd isn't set
    bool IsLateSignup,
    DateTime? CheckedInAt,
    string YouthClub,
    bool PhotoConsent,
    string AdminNote,
    string MessageToParticipant,
    string PaymentNote,
    string? CommentNote,
    string? HeroForceNote,
    string? JuniorContact,
    string? JuniorComment,
    string? SleepingNote,
    // The Wear box: the participant's orders (see ParticipantWearOrderDto)
    IReadOnlyList<ParticipantWearOrderDto> WearOrders,
    // The Indgang/Mad box: the tickets (see ParticipantTicketDto) and ordered portions for each meal
    IReadOnlyList<ParticipantTicketDto> Tickets,
    IReadOnlyList<ParticipantMealDto> Meals,
    // The Soveplads box. null until sleeping places are ported (see ParticipantSleepingPlaceDto).
    IReadOnlyList<ParticipantSleepingPlaceDto>? SleepingPlaces,
    // The IDkort box
    ParticipantIdCardDto IdCard
);

// The IDkort box of the previous system participant page (visdeltager.phtml, #id-card-content): the participant's cropped photo,
// the buttons "Foto upload" and "Idkort", and "Skabelon:" with the ID card template, which can be changed by clicking it.
// - PhotoUrl is the API address of the participant's cropped photo (ParticipantModel::fetchCroppedPhoto), or null when
//   there is none. It changes when a new photo is uploaded. The previous system keeps the photos in its public uploads folder;
//   here they need login.
// - TemplateId and TemplateName are the participant's own template (participantidtemplates), or null for the default.
// - DefaultTemplateName is the template of the participant's category (brugerkategorier_idtemplates), or null.
// - "Skabelon:" shows TemplateName, or "Default ({DefaultTemplateName})", or "Default (ingen)". Choosing "Default"
//   removes the participant's own template (ParticipantModel::updateParticipantIdTemplate).
public record ParticipantIdCardDto(string? PhotoUrl, int? TemplateId, string? TemplateName, string? DefaultTemplateName);

// A template in the participant page's "Skabelon:" select
public record IdCardTemplateOptionDto(int Id, string Name);

// One row of the Aktivitetstilmeldinger box of the previous system participant page (visdeltager.phtml, .activity-signup):
// Aktivitet ("Title / TitleEnglish", linked to the activity), Tid ("Onsdag 10:00 -> Onsdag 14:00"), Prio and S / SL.
// Priority is shown as it is: 1-4 for players, and 0 (from the previous system signup) or 1 for game masters.
public record ParticipantActivitySignupDto(
    int ActivityId,
    string Title,
    string TitleEnglish,
    int ScheduleId,
    DateTime Start,
    DateTime End,
    int Priority,
    RunSeatRole Role);

// What the participant is on a row of the Aktiviteter box (the previous system pladser.type): "spiller", "spilleder", or
// "designer" for a designer's own game
[JsonConverter(typeof(JsonStringEnumConverter<ParticipantActivityRole>))]
public enum ParticipantActivityRole
{
    Player,
    GameMaster,
    Designer
}

// One row of the Aktiviteter box of the previous system participant page (visdeltager.phtml, .aktivitetboxen):
// Aktivitet (Title, linked to the activity), Tid ("Onsdag 10:00 -> Onsdag 14:00"), S / SL (Role), Hold (RunNumber,
// linked to the run) and Sted ("RoomName, RoomLocation").
// The rows of a board game designer's own game and of the activities with automatic signup have no run, so RunId and
// RunNumber are null and the room is the schedule's meeting room, which can be missing.
public record ParticipantActivityDto(
    int ActivityId,
    string Title,
    DateTime Start,
    DateTime End,
    ParticipantActivityRole Role,
    int? RunId,
    int? RunNumber,
    string? RoomName,
    string? RoomLocation);

// The line of the Indgang/Mad box a ticket is shown on
[JsonConverter(typeof(JsonStringEnumConverter<TicketLine>))]
public enum TicketLine
{
    // "Indgang"
    Entrance,
    // "Overnatning"
    Sleeping,
    // "Andet"
    Other
}

// One ticket (the previous system indgang) in the Indgang/Mad box of the previous system participant page (visdeltager.phtml,
// #indgang_mad_info). The Indgang and Overnatning lines show "Partout", or else the short Danish name of Day
// ("Ons") (Indgang::getShortDescription). The Andet line shows Name. Each line joins its tickets with ", ".
// The previous system added " (Digital)" for a type with "digital" in its name; that was dropped (the user, 2026-11-25).
// - The tickets are the participant's tickets, in ticket type id order (DeltagereIndgang::getDeltagerIndgang).
// - Line comes from the ticket type's Kind (see TicketLineOf): Entrance and Sleeping have their own lines, Alea
//   membership and the other kinds are on the Andet line. The previous system matched words in the name, so a type with both
//   "indgang" and "overnatning" was on both lines; a Fastasys type has one kind (agreed 2026-11-24).
// - Name is the ticket type's name. The previous system showed "Fest" for its type "Ottofest" and "Champagne" for
//   "Ottofest - Champagne"; the name is now only a label, shown as it is.
public record ParticipantTicketDto(TicketLine Line, bool IsAllConvention, DateOnly Day, string Name);

// One meal on the Mad list of the Indgang/Mad box:
// "{short Danish name of Time's day} {Category} — (Udleveret|Ikke udleveret)".
// To fill it when food is ported:
// - The meals are the participant's deltagere_madtider rows, ordered by madtider.dato
//   (DeltagereMadtider::getDeltagerMadtider).
// - Time is madtider.dato (a UTC instant; the box shows its Copenhagen day). Category is mad.kategori of the meal's
//   mad_id.
// - IsReceived is deltagere_madtider.received = 1.
public record ParticipantMealDto(DateTime Time, string Category, bool IsReceived, int Quantity, int HandedOut, string CategoryEnglish);

// One row of the Soveplads box (visdeltager.phtml, #sleeping): Tidsrum "{Starts} -> {Ends}" and Sted (Room).
// The previous system writes each day with PHP date('l, j/n'), e.g. "Wednesday, 24/3", with English day names on a Danish page.
// To fill it when sleeping places are ported:
// - The rows are the participant's participants_sleepingplaces rows, ordered by starts
//   (ParticipantModel::getSleepDataForParticipant). The previous system's edit page saves each night as 22:00 to 10:00 the
//   next day, or the whole convention as one row.
// - Starts and Ends are UTC instants; the box shows their Copenhagen days.
// - Room is the room's name (lokaler.beskrivelse).
public record ParticipantSleepingPlaceDto(DateTime Starts, DateTime Ends, string Room);

// One line of the Wear box on the previous system participant page (visdeltager.phtml, #wear_info):
// "{Amount} stk. {Name}, str. {Size} — {UnitPrice × Amount},- ({UnitPrice},-) — (Udleveret|Ikke udleveret)".
// - The orders are the participant's wear orders, in id order (the previous system has no ORDER BY).
// - Name is DeltagereWear::getWearName('da', false): the wear's navn, then "-" + desc_da of each non-size
//   attribute (deltagere_wear_order_attributes → wear_attributes) in the order model, design, color.
// - Size is desc_da of the order's attribute of type "size", or null when it has none.
// - UnitPrice is wearpriser.pris of the order's wearpris_id (the price for the participant's category, chosen
//   when the order was made). Whole DKK, like the rest of the prices. The price breakdown's "Wear" line is the
//   sum of UnitPrice × Amount (Deltagere::calcWear).
// - IsReceived is deltagere_wear_order.received = 't'.
public record ParticipantWearOrderDto(int Amount, string Name, string? Size, int UnitPrice, bool IsReceived);

public record ParticipantCategoryDto(int Id, string Name);

public record OrganizerAreaDto(int Id, string NameDanish, string? NameEnglish);

public record CountryDto(string Code, string NameDanish, string NameEnglish);

public record GameOptionDto(int Id, string Title, string TitleEnglish);

public record LodgingSearchRoomDto(int Id, string Name);

public record LodgingSearchOptionsDto(IReadOnlyList<LodgingSearchRoomDto> Rooms, DateOnly[] Nights);

// The choices of the selects on the participant page and in the forms
public record ParticipantOptionsDto(
    IReadOnlyList<ParticipantCategoryDto> Categories,
    IReadOnlyList<OrganizerAreaDto> OrganizerAreas,
    IReadOnlyList<CountryDto> Countries,
    IReadOnlyList<GameOptionDto> Games,
    // The ID card templates, in id order (the previous system ParticipantModel::fetchTemplateSelectData)
    IReadOnlyList<IdCardTemplateOptionDto> IdCardTemplates,
    // The ticket types for the search box's Indgang section, in id order (the previous system ParticipantModel::getAllIndgang)
    IReadOnlyList<TicketTypeOptionDto> TicketTypes,
    IReadOnlyList<GameOptionDto> Activities,
    LodgingSearchOptionsDto? Lodging = null
);

// The fields of the previous system create form (deltager/opret)
public abstract record ParticipantFieldsDto
{
    public DateOnly? BirthDate { get; init; }
    public int CategoryId { get; init; }
    public int AmountPaid { get; init; }
    public string? FirstName { get; init; }
    public string? LastName { get; init; }
    public string? Email { get; init; }
    public string? AddressLine1 { get; init; }
    public string? AddressLine2 { get; init; }
    public string? ZipCode { get; init; }
    public string? City { get; init; }
    public string? PhoneNumber { get; init; }
    public PreferredLanguage PreferredLanguage { get; init; }
    public bool SuperHero { get; init; }
    public bool IsAuthorOrDesigner { get; init; }
    public bool SetupHelpMonday { get; init; }
    public bool SetupHelpTuesday { get; init; }
    public int DesiredActivities { get; init; }
    public int DesiredHeroTasks { get; init; }
    public bool SuperGameMaster { get; init; }
    public string? YouthClub { get; init; }

    // The previous system's forms have Land, Arrangørområde, Scenarie and (on create) the activity languages, but ignore them
    // because the columns were renamed. Fixed on 2026-11-11: they are saved.
    // Land: null keeps the country (DK on create)
    public string? CountryCode { get; init; }

    // null is "Intet arrangørområde" / "Intet scenarie/brætspil"
    public int? OrganizerAreaId { get; init; }
    public int? GameActivityId { get; init; }

    // Only used when at least one is ticked, as in the previous system edit form; otherwise a new participant gets dansk
    // (the column default) and an existing one keeps their languages
    public IReadOnlyList<ParticipantLanguage>? ActivityLanguages { get; init; }
}

public record CreateParticipantDto : ParticipantFieldsDto;

// The fields of the previous system edit form (deltager/retdeltager): the create fields plus Annulleret
public record UpdateParticipantDto : ParticipantFieldsDto
{
    public bool IsAnnulled { get; init; }
}

// The previous system deltager/ajax/editable/:id: changes one field from the participant page
public record UpdateParticipantFieldDto(JsonElement Value);

// One search: the quick search from the page header, or the search box with its logic and how it is combined with
// the result of the steps before it. The previous system kept the result in the session; here the browser sends the searches
// again (they are kept in the URL, agreed 2026-11-11).
public record ParticipantSearchStepDto(
    string? Quick,
    ParticipantCriteria? Criteria,
    SearchLogic Logic = SearchLogic.And,
    SearchCombination Combination = SearchCombination.New
);

// The previous system deltager/visalle and deltager/search_result with the chosen extra columns ("Tilføj/fjern kolonne").
// No steps lists every participant.
public record SearchParticipantsDto(IReadOnlyList<ParticipantSearchStepDto>? Steps, IReadOnlyList<string>? Columns);

// Id and "fornavn efternavn" are always shown; Values has the chosen columns
public record ParticipantRowDto(int Id, string Name, IReadOnlyDictionary<string, object?> Values);

// DirectId: the participant a lone quick search goes straight to (an id, a badge, or the only participant found)
public record ParticipantSearchResultDto(int? DirectId, IReadOnlyList<ParticipantRowDto> Rows);

[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = "ParticipantView")]
[AuditChanges]
public class ParticipantsController : ControllerBase
{
    // Column sizes of the previous system deltagere
    private const int MaxTinyUnsigned = 255;
    private const int MinTinySigned = -128;
    private const int MaxTinySigned = 127;

    private const string NotFoundMessage = "Participant not found";

    // A URL can only hold so many searches; this is far more than anyone combines by hand
    private const int MaxSearchSteps = 20;

    private readonly FastasysDbContext _db;
    private readonly IAuthorizationService _authorization;
    private readonly ILogger<ParticipantsController> _logger;
    private readonly ConventionOptions _convention;

    public ParticipantsController(
        FastasysDbContext db,
        IAuthorizationService authorization,
        ILogger<ParticipantsController> logger,
        IOptions<ConventionOptions> convention)
    {
        _db = db;
        _authorization = authorization;
        _logger = logger;
        _convention = convention.Value;
    }

    // The previous system deltager/visalle without a search: every participant in id order
    [HttpGet]
    public async Task<ActionResult<IEnumerable<ParticipantSummaryDto>>> GetAll()
    {
        var participants = await _db.Participants
            .AsNoTracking()
            .OrderBy(p => p.Id)
            .Select(p => new ParticipantSummaryDto(p.Id, p.FirstName + " " + p.LastName))
            .ToListAsync();

        return Ok(participants);
    }

    // The previous system deltager/visdeltager/:id:. Like the previous system, the id may also be a scanned badge (EAN-8 or EAN-13).
    [HttpGet("{id:long}")]
    public async Task<ActionResult<ParticipantDto>> Get(long id)
    {
        var participantId = ToParticipantId(id);
        if (participantId == null) return NotFound(new { message = NotFoundMessage });

        var participant = await LoadAsync(participantId.Value);
        if (participant == null) return NotFound(new { message = NotFoundMessage });

        return Ok(await ToDtoAsync(participant));
    }

    // The previous system deltager/visalle, the quick search (IndexController::main + showSearchResult) and the search box
    // (deltager/ajax/parametersearch). The searches are run in order, each combined with the result so far.
    [HttpPost("search")]
    public async Task<ActionResult<ParticipantSearchResultDto>> Search([FromBody] SearchParticipantsDto dto)
    {
        var ct = HttpContext?.RequestAborted ?? CancellationToken.None;
        var steps = dto.Steps ?? [];
        var columns = dto.Columns ?? [];

        var (isValid, error) = ValidateSearch(steps, columns);
        if (!isValid)
            return BadRequest(new { message = error });

        if (
            columns.Any(c => ParticipantColumns.All[c].EditorsOnly)
            && !(await _authorization.AuthorizeAsync(User, "ParticipantManagement")).Succeeded
        )
        {
            return Forbid();
        }

        var activityIds = steps.Select(s => s.Criteria?.ActivityId).OfType<int>().Distinct().ToArray();
        if (activityIds.Length > 0 && !(await _authorization.AuthorizeAsync(User, "ActivityView")).Succeeded)
        {
            return Forbid();
        }

        var lodgingCriteria = steps
            .Select(step => step.Criteria?.Lodging)
            .OfType<LodgingSearchCriterion>()
            .Distinct()
            .ToArray();
        if (lodgingCriteria.Length > 0 && !LodgingAccess.MayView(User))
            return Forbid();
        var lodgingMatches = await ReadLodgingMatches(lodgingCriteria, ct);

        // A signup wish or a self-authored activity is not a team seat. Ignore all seats on cancelled schedules.
        var activityParticipants = new Dictionary<int, HashSet<int>>();
        if (activityIds.Length > 0)
        {
            var assignments = await _db.RunSeats.AsNoTracking()
                .Where(seat => activityIds.Contains(seat.Run.Schedule.ActivityId) && seat.Run.Schedule.CancelledAt == null)
                .Select(seat => new { seat.Run.Schedule.ActivityId, seat.ParticipantId })
                .Distinct()
                .ToListAsync(ct);
            activityParticipants = assignments
                .GroupBy(assignment => assignment.ActivityId)
                .ToDictionary(group => group.Key, group => group.Select(assignment => assignment.ParticipantId).ToHashSet());
        }

        var participants = await _db
            .Participants.AsNoTracking()
            .Include(p => p.Category)
            .Include(p => p.Country)
            .Include(p => p.OrganizerArea)
            .Include(p => p.GameActivity)
            .Include(p => p.Tickets)
            .Include(p => p.HeroAvailability)
            .OrderBy(p => p.Id)
            .ToListAsync(ct);
        var year = CopenhagenNow().Year;

        IReadOnlyList<int>? found = null;
        foreach (var step in steps)
        {
            // A quick search always starts a new search, as in the previous system
            if (step.Quick is { } quickText)
            {
                found = ParticipantSearch.Quick(participants, quickText, year);
                continue;
            }

            var criteria = step.Criteria!;
            var matches = criteria.Lodging is { } lodging ? lodgingMatches.GetValueOrDefault(lodging) : null;
            var seats = criteria.ActivityId is { } activityId ? activityParticipants.GetValueOrDefault(activityId) : null;
            found = ParticipantSearch.Combine(
                found,
                ParticipantSearch.Advanced(participants, criteria, step.Logic, year, matches, seats),
                step.Combination
            );
        }

        var ids = (found ?? participants.Select(p => p.Id)).ToHashSet();
        int? directId = null;
        if (steps is [{ Quick: { } quick }])
        {
            directId = ParticipantSearch.DirectId(quick, participants.Select(p => p.Id).ToHashSet(), year)
                ?? (ids.Count == 1 ? ids.Single() : null);
        }

        var rows = participants
            .Where(p => ids.Contains(p.Id))
            .Select(p => new ParticipantRowDto(
                p.Id,
                p.FirstName + " " + p.LastName,
                columns.Distinct().ToDictionary(c => c, c => ParticipantColumns.All[c].Value(p))
            ))
            .ToList();

        return Ok(new ParticipantSearchResultDto(directId, rows));
    }

    private async Task<Dictionary<LodgingSearchCriterion, HashSet<int>>> ReadLodgingMatches(
        LodgingSearchCriterion[] criteria,
        CancellationToken ct
    )
    {
        if (criteria.Length == 0)
            return [];

        var calendar = await LodgingPlanner.ReadCalendar(_db, _convention, ct);
        if (calendar.Nights.Length == 0)
            return [];

        var roomIds = criteria.Select(filter => filter.RoomId).Distinct().ToArray();
        var assignments = await LodgingPlanner
            .Assignments(_db, calendar.Nights)
            .AsNoTracking()
            .Where(item => item.RoomId.HasValue && roomIds.Contains(item.RoomId.Value))
            .Select(item => new
            {
                item.RoomId,
                item.Date,
                item.ParticipantId,
            })
            .ToListAsync(ct);
        var assignmentsByRoom = assignments.ToLookup(item => item.RoomId);
        return criteria.ToDictionary(
            filter => filter,
            filter =>
                assignmentsByRoom[filter.RoomId]
                    .Where(item => filter.Night is null || item.Date == filter.Night)
                    .Select(item => item.ParticipantId)
                    .ToHashSet()
        );
    }

    private async Task<LodgingSearchOptionsDto> ReadLodgingOptions(CancellationToken ct)
    {
        var calendar = await LodgingPlanner.ReadCalendar(_db, _convention, ct);
        if (calendar.Nights.Length == 0)
            return new LodgingSearchOptionsDto([], []);

        var assignedRoomIds = LodgingPlanner
            .Assignments(_db, calendar.Nights)
            .Where(item => item.RoomId.HasValue)
            .Select(item => item.RoomId);
        var rooms = await _db
            .Rooms.AsNoTracking()
            .Where(room => room.AllowsSleeping || assignedRoomIds.Contains(room.Id))
            .OrderBy(room => room.Name)
            .ThenBy(room => room.Id)
            .Select(room => new LodgingSearchRoomDto(room.Id, room.Name))
            .ToListAsync(ct);
        return new LodgingSearchOptionsDto(rooms, calendar.Nights);
    }

    [HttpGet("options")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<ParticipantOptionsDto>> GetOptions()
    {
        // Sorting by Danish name happens in the browser (the previous system: ORDER BY name_da COLLATE utf8mb4_danish_ci)
        var categories = await _db.ParticipantCategories.AsNoTracking().OrderBy(c => c.Id)
            .Select(c => new ParticipantCategoryDto(c.Id, c.Name)).ToListAsync();
        var areas = await _db.OrganizerAreas.AsNoTracking().Where(a => !a.IsArchived).OrderBy(a => a.Id)
            .Select(a => new OrganizerAreaDto(a.Id, a.NameDanish, a.NameEnglish)).ToListAsync();
        var countries = await _db.Countries.AsNoTracking().OrderBy(c => c.Code)
            .Select(c => new CountryDto(c.Code, c.NameDanish, c.NameEnglish)).ToListAsync();
        // The search picker includes every activity type. Match the catalog's access rules, including hidden titles.
        var activityOptions = (await _authorization.AuthorizeAsync(User, "ActivityView")).Succeeded
            ? await _db.Activities.AsNoTracking().OrderBy(a => a.Id)
                .Select(a => new { a.Id, a.Title, a.TitleEnglish, a.Type }).ToListAsync()
            : [];
        var activities = activityOptions.Select(a => new GameOptionDto(a.Id, a.Title, a.TitleEnglish)).ToList();
        // Keep the old response field for staff clients that still consume it.
        var games = activityOptions.Where(a => a.Type is ActivityType.BoardGame or ActivityType.Scenario)
            .Select(a => new GameOptionDto(a.Id, a.Title, a.TitleEnglish)).ToList();
        var idCardTemplates = await _db.IdCardTemplates.AsNoTracking().OrderBy(t => t.Id)
            .Select(t => new IdCardTemplateOptionDto(t.Id, t.Name)).ToListAsync();
        var ticketTypes = await _db.TicketTypes.AsNoTracking().OrderBy(t => t.Id)
            .Select(t => new TicketTypeOptionDto(t.Id, t.Name, t.Day, t.Kind, t.IsAllConvention)).ToListAsync();

        var lodging = LodgingAccess.MayView(User)
            ? await ReadLodgingOptions(HttpContext?.RequestAborted ?? CancellationToken.None)
            : null;
        return Ok(new ParticipantOptionsDto(categories, areas, countries, games, idCardTemplates, ticketTypes, activities, lodging));
    }

    // The previous system deltager/opret ("Opret deltager")
    [HttpPost]
    [Authorize(Policy = "ParticipantManagement")]
    public async Task<ActionResult<ParticipantDto>> Create([FromBody] CreateParticipantDto dto)
    {
        var (isValid, error) = await ValidateAsync(dto);
        if (!isValid) return BadRequest(new { message = error });

        var now = DateTime.UtcNow;
        var participant = new Participant { CreatedAt = now, UpdatedAt = now, SignedUpAt = now };
        Apply(participant, dto);
        Normalize(participant);

        // Two participants created at the same time can get the same lowest free id; the second one tries again
        const int attempts = 3;
        for (var attempt = 1; ; attempt++)
        {
            var usedIds = await _db.Participants.Select(p => p.Id).ToListAsync();
            participant.Id = ParticipantRules.LowestFreeId(usedIds);
            _db.Participants.Add(participant);
            try
            {
                await _db.SaveChangesAsync();
                break;
            }
            catch (DbUpdateException) when (attempt < attempts)
            {
                _db.Entry(participant).State = EntityState.Detached;
            }
        }

        _logger.LogInformation("Participant {ParticipantId} created by user {UserId}", participant.Id, CurrentUserId());

        var created = await LoadAsync(participant.Id);
        return CreatedAtAction(nameof(Get), new { id = participant.Id }, await ToDtoAsync(created!));
    }

    // The previous system deltager/update/:id: ("Opdater deltager")
    [HttpPut("{id:int}")]
    [Authorize(Policy = "ParticipantManagement")]
    public async Task<ActionResult<ParticipantDto>> Update(int id, [FromBody] UpdateParticipantDto dto)
    {
        var participant = await _db.Participants.FindAsync(id);
        if (participant == null) return NotFound(new { message = NotFoundMessage });

        var (isValid, error) = await ValidateAsync(dto);
        if (!isValid) return BadRequest(new { message = error });

        var amountPaid = participant.AmountPaid;
        var hasAuditedPayments = await _db.ParticipantBankPayments.AnyAsync(row => row.ParticipantId == id);
        Apply(participant, dto);
        // Existing profile forms still work, but cannot overwrite an audited balance (including stale forms).
        if (hasAuditedPayments) participant.AmountPaid = amountPaid;
        participant.IsAnnulled = dto.IsAnnulled;
        Normalize(participant);
        participant.UpdatedAt = DateTime.UtcNow;
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new { message = "The participant balance changed. Reload and retry." });
        }

        _logger.LogInformation("Participant {ParticipantId} updated by user {UserId}", id, CurrentUserId());

        return Ok(await ToDtoAsync((await LoadAsync(id))!));
    }

    // The previous system deltager/ajax/editable/:id: (click-to-edit on the participant page) and deltager/updatenote (the
    // note pages). Only the fields the participant page offers can be changed; the previous system set any column it was sent.
    [HttpPut("{id:int}/fields/{field}")]
    [Authorize(Policy = "ParticipantManagement")]
    public async Task<ActionResult<ParticipantDto>> UpdateField(int id, string field, [FromBody] UpdateParticipantFieldDto dto)
    {
        var participant = await _db.Participants.FindAsync(id);
        if (participant == null) return NotFound(new { message = NotFoundMessage });

        if (field == "amountPaid" && await _db.ParticipantBankPayments.AnyAsync(row => row.ParticipantId == id))
            return Conflict(new { message = "Audited payments must be corrected through Payments." });

        var (isValid, error) = await ApplyFieldAsync(participant, field, dto.Value);
        if (!isValid) return BadRequest(new { message = error });

        Normalize(participant);
        participant.UpdatedAt = DateTime.UtcNow;
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new { message = "The participant balance changed. Reload and retry." });
        }

        _logger.LogInformation("Participant {ParticipantId} field {Field} updated by user {UserId}", id, field, CurrentUserId());

        return Ok(await ToDtoAsync((await LoadAsync(id))!));
    }

    // The previous system deltager/delete/:id: ("Slet for pokker"). The previous system only offers it for annulled participants; that is
    // now checked here too. Their seats on runs, their signup wishes, their tickets, their meals, their wear and their
    // hero force availability are removed with them, as in the previous system.
    [HttpDelete("{id:int}")]
    [Authorize(Policy = "ParticipantManagement")]
    public async Task<IActionResult> Delete(int id)
    {
        var participant = await _db.Participants.FindAsync(id);
        if (participant == null) return NotFound(new { message = NotFoundMessage });

        if (!participant.IsAnnulled)
        {
            return Conflict(new { message = "Only annulled participants can be deleted" });
        }

        if (await _db.ParticipantBankPayments.AnyAsync(row => row.ParticipantId == id))
            return Conflict(new { message = "Participant has an audited payment history and cannot be deleted." });

        _db.RunSeats.RemoveRange(_db.RunSeats.Where(s => s.ParticipantId == id));
        _db.ScheduleSignups.RemoveRange(_db.ScheduleSignups.Where(s => s.ParticipantId == id));
        _db.ParticipantPhotos.RemoveRange(_db.ParticipantPhotos.Where(s => s.ParticipantId == id));
        _db.ParticipantTickets.RemoveRange(_db.ParticipantTickets.Where(t => t.ParticipantId == id));
        // The meals (ParticipantFoods) go with the participant through the database's cascade delete
        // Deltagere::removeAllWear and removeDiySignup
        _db.ParticipantWearOrders.RemoveRange(_db.ParticipantWearOrders.Where(o => o.ParticipantId == id));
        _db.ParticipantHeroAvailability.RemoveRange(_db.ParticipantHeroAvailability.Where(a => a.ParticipantId == id));
        _db.Participants.Remove(participant);
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // Something else still refers to the participant
            return Conflict(new { message = "Could not delete the participant" });
        }

        _logger.LogInformation("Participant {ParticipantId} deleted by user {UserId}", id, CurrentUserId());

        return Ok(new { message = "Participant deleted successfully" });
    }

    // A participant id, or the id in a scanned badge (the previous system ParticipantModel::findDeltager)
    private static int? ToParticipantId(long input)
    {
        var text = input.ToString(CultureInfo.InvariantCulture);
        var fromBarcode = ParticipantRules.IdFromBarcode(text, CopenhagenNow().Year);
        var id = fromBarcode ?? input;
        return id is > 0 and <= int.MaxValue ? (int)id : null;
    }

    private static DateTime CopenhagenNow() =>
        TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, "Europe/Copenhagen");

    // Returns whether the searches and columns can be used and, if not, why
    private static (bool IsValid, string Error) ValidateSearch(IReadOnlyList<ParticipantSearchStepDto> steps, IReadOnlyList<string> columns)
    {
        if (steps.Count > MaxSearchSteps) return (false, $"At most {MaxSearchSteps} searches can be combined");
        foreach (var step in steps)
        {
            if ((step.Quick == null) == (step.Criteria == null)) return (false, "A search is either a quick search or search criteria");
            if (!Enum.IsDefined(step.Logic)) return (false, "Unknown search logic");
            if (!Enum.IsDefined(step.Combination)) return (false, "Unknown search combination");
            if (step.Criteria?.Lodging is { RoomId: <= 0 }) return (false, "Invalid lodging room");
            if (!string.IsNullOrWhiteSpace(step.Criteria?.Game))
            {
                return (false, "The own-game search field was retired; select an activity instead");
            }
            if (step.Criteria?.ActivityId is <= 0) return (false, "Unknown activity");
            if (step.Criteria is { } c && (!Enum.IsDefined(c.BirthDateRange) || (c.ActivityLanguages?.Any(l => !Enum.IsDefined(l)) ?? false)))
            {
                return (false, "Unknown search value");
            }
        }

        var unknown = columns.FirstOrDefault(c => !ParticipantColumns.All.ContainsKey(c));
        return unknown == null ? (true, string.Empty) : (false, $"Unknown column {unknown}");
    }

    // Returns whether the form fields are valid and, if not, why
    private async Task<(bool IsValid, string Error)> ValidateAsync(ParticipantFieldsDto dto)
    {
        if (!await _db.ParticipantCategories.AnyAsync(c => c.Id == dto.CategoryId)) return (false, "Unknown category");
        if (!Enum.IsDefined(dto.PreferredLanguage)) return (false, "Unknown preferred language");

        var (textValid, textError) = ValidateLengths(
            ("First name", dto.FirstName, 128),
            ("Last name", dto.LastName, 256),
            ("Email", dto.Email, 512),
            ("Address", dto.AddressLine1, 128),
            ("Address line 2", dto.AddressLine2, 128),
            ("Zip code", dto.ZipCode, 32),
            ("City", dto.City, 128),
            ("Phone number", dto.PhoneNumber, 32),
            ("Youth club", dto.YouthClub, 128));
        if (!textValid) return (false, textError);

        if (dto.DesiredActivities is < 0 or > MaxTinyUnsigned) return (false, $"Desired activities must be between 0 and {MaxTinyUnsigned}");
        if (dto.DesiredHeroTasks is < 0 or > MaxTinyUnsigned) return (false, $"Desired hero tasks must be between 0 and {MaxTinyUnsigned}");

        if (dto.CountryCode != null && !await IsKnownCountryAsync(dto.CountryCode)) return (false, "Unknown country");
        if (dto.OrganizerAreaId != null && !await IsKnownOrganizerAreaAsync(dto.OrganizerAreaId.Value)) return (false, "Unknown organizer area");
        if (dto.GameActivityId != null && !await IsKnownGameAsync(dto.GameActivityId.Value)) return (false, "Unknown scenario or board game");
        if (dto.ActivityLanguages != null && dto.ActivityLanguages.Any(l => !Enum.IsDefined(l))) return (false, "Unknown activity language");

        return (true, string.Empty);
    }

    private Task<bool> IsKnownCountryAsync(string code) => _db.Countries.AnyAsync(c => c.Code == code);

    private Task<bool> IsKnownOrganizerAreaAsync(int id) => _db.OrganizerAreas.AnyAsync(a => a.Id == id && !a.IsArchived);

    // The participant page and the forms only offer scenarios and board games (the previous system ParticipantModel::getGames)
    private Task<bool> IsKnownGameAsync(int id) =>
        _db.Activities.AnyAsync(a => a.Id == id && (a.Type == ActivityType.BoardGame || a.Type == ActivityType.Scenario));

    private static (bool IsValid, string Error) ValidateLengths(params (string Name, string? Value, int Max)[] fields)
    {
        foreach (var (name, value, max) in fields)
        {
            if ((value?.Length ?? 0) > max) return (false, $"{name} can be at most {max} characters");
        }

        return (true, string.Empty);
    }

    private static void Apply(Participant participant, ParticipantFieldsDto dto)
    {
        participant.BirthDate = dto.BirthDate;
        participant.CategoryId = dto.CategoryId;
        participant.AmountPaid = dto.AmountPaid;
        participant.FirstName = dto.FirstName ?? string.Empty;
        participant.LastName = dto.LastName ?? string.Empty;
        participant.Email = dto.Email ?? string.Empty;
        participant.AddressLine1 = dto.AddressLine1 ?? string.Empty;
        participant.AddressLine2 = dto.AddressLine2 ?? string.Empty;
        participant.ZipCode = dto.ZipCode ?? string.Empty;
        participant.City = dto.City ?? string.Empty;
        participant.PhoneNumber = dto.PhoneNumber ?? string.Empty;
        participant.PreferredLanguage = dto.PreferredLanguage;
        participant.SuperHero = dto.SuperHero;
        participant.IsAuthorOrDesigner = dto.IsAuthorOrDesigner;
        participant.SetupHelpMonday = dto.SetupHelpMonday;
        participant.SetupHelpTuesday = dto.SetupHelpTuesday;
        participant.DesiredActivities = dto.DesiredActivities;
        participant.DesiredHeroTasks = dto.DesiredHeroTasks;
        participant.SuperGameMaster = dto.SuperGameMaster;
        participant.YouthClub = dto.YouthClub ?? string.Empty;
        participant.OrganizerAreaId = dto.OrganizerAreaId;
        // The participant form no longer sends an own-game field. Preserve old links
        // on a normal edit, while accepting an explicit non-null value from older staff clients.
        if (dto.GameActivityId.HasValue) participant.GameActivityId = dto.GameActivityId;
        if (dto.CountryCode != null) participant.CountryCode = dto.CountryCode;
        if (dto.ActivityLanguages is { Count: > 0 })
        {
            participant.ActivityLanguages = dto.ActivityLanguages.Distinct().Order().ToList();
        }
    }

    // The previous system Deltagere::insert and ::update normalize the phone number and e-mail on every save
    private static void Normalize(Participant participant)
    {
        participant.PhoneNumber = ParticipantRules.NormalizePhone(participant.PhoneNumber);
        participant.Email = ParticipantRules.NormalizeEmail(participant.Email);
    }

    // Sets one field from the participant page. Returns whether the value was valid and, if not, why.
    private async Task<(bool IsValid, string Error)> ApplyFieldAsync(Participant p, string field, JsonElement value)
    {
        switch (field)
        {
            // The previous system edits the name and the address as one text each; they are two fields each here, so a name
            // or address with spaces is no longer split wrongly (bug fixed on 2026-11-11)
            case "firstName": return SetText(value, 128, v => p.FirstName = v);
            case "lastName": return SetText(value, 256, v => p.LastName = v);
            case "addressLine1": return SetText(value, 128, v => p.AddressLine1 = v);
            case "addressLine2": return SetText(value, 128, v => p.AddressLine2 = v);
            case "nickname": return SetText(value, 256, v => p.Nickname = v);
            case "email": return SetText(value, 512, v => p.Email = v);
            case "phoneNumber": return SetText(value, 32, v => p.PhoneNumber = v);
            case "zipCode": return SetText(value, 32, v => p.ZipCode = v);
            case "city": return SetText(value, 128, v => p.City = v);
            case "youthClub": return SetText(value, 128, v => p.YouthClub = v);
            case "adminNote": return SetText(value, null, v => p.AdminNote = v);
            case "messageToParticipant": return SetText(value, null, v => p.MessageToParticipant = v);
            case "paymentNote": return SetText(value, null, v => p.PaymentNote = v);
            case "commentNote": return SetText(value, null, v => p.CommentNote = v);
            case "heroForceNote": return SetText(value, null, v => p.HeroForceNote = v);
            case "juniorContact": return SetText(value, null, v => p.JuniorContact = v);
            case "juniorComment": return SetText(value, null, v => p.JuniorComment = v);
            case "sleepingNote": return SetText(value, null, v => p.SleepingNote = v);

            case "photoConsent": return SetBool(value, v => p.PhotoConsent = v);
            case "isAuthorOrDesigner": return SetBool(value, v => p.IsAuthorOrDesigner = v);
            case "superGameMaster": return SetBool(value, v => p.SuperGameMaster = v);
            case "juniorGameMaster": return SetBool(value, v => p.JuniorGameMaster = v);
            case "superRulesGuide": return SetBool(value, v => p.SuperRulesGuide = v);
            case "setupHelpMonday": return SetBool(value, v => p.SetupHelpMonday = v);
            case "setupHelpTuesday": return SetBool(value, v => p.SetupHelpTuesday = v);
            case "financialSupport": return SetBool(value, v => p.FinancialSupport = v);
            case "isAnnulled": return SetBool(value, v => p.IsAnnulled = v);
            case "isActivityLocked": return SetBool(value, v => p.IsActivityLocked = v);

            case "amountPaid": return SetInt(value, int.MinValue, int.MaxValue, v => p.AmountPaid = v);
            case "extraVouchers": return SetInt(value, MinTinySigned, MaxTinySigned, v => p.ExtraVouchers = v);
            case "desiredActivities": return SetInt(value, 0, MaxTinyUnsigned, v => p.DesiredActivities = v);
            case "desiredHeroTasks": return SetInt(value, 0, MaxTinyUnsigned, v => p.DesiredHeroTasks = v);
            case "maxGameMasterRuns": return SetOptionalInt(value, 0, MaxTinyUnsigned, v => p.MaxGameMasterRuns = v);
            case "maxRulesGuideGames": return SetOptionalInt(value, 0, MaxTinyUnsigned, v => p.MaxRulesGuideGames = v);

            // The previous system stored 0000-00-00 when the date couldn't be read; an invalid date is now refused (bug fixed
            // on 2026-11-11). null means unknown.
            case "birthDate":
                if (value.ValueKind == JsonValueKind.Null) { p.BirthDate = null; return (true, string.Empty); }
                if (value.ValueKind == JsonValueKind.String
                    && DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                {
                    p.BirthDate = date;
                    return (true, string.Empty);
                }
                return (false, "Birth date must be a date (yyyy-MM-dd) or null");

            case "pronouns":
                if (value.ValueKind == JsonValueKind.String && ParticipantRules.IsValidPronouns(value.GetString()))
                {
                    p.Pronouns = value.GetString()!;
                    return (true, string.Empty);
                }
                return (false, "Unknown pronouns");

            case "preferredLanguage":
                if (value.ValueKind == JsonValueKind.String && Enum.TryParse<PreferredLanguage>(value.GetString(), out var language)
                    && Enum.IsDefined(language) && !int.TryParse(value.GetString(), out _))
                {
                    p.PreferredLanguage = language;
                    return (true, string.Empty);
                }
                return (false, "Unknown preferred language");

            case "categoryId":
                if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var categoryId)
                    && await _db.ParticipantCategories.AnyAsync(c => c.Id == categoryId))
                {
                    p.CategoryId = categoryId;
                    return (true, string.Empty);
                }
                return (false, "Unknown category");

            case "countryCode":
                if (value.ValueKind == JsonValueKind.String && value.GetString() is { } code
                    && await IsKnownCountryAsync(code))
                {
                    p.CountryCode = code;
                    return (true, string.Empty);
                }
                return (false, "Unknown country");

            // The previous system "Intet arrangørområde" clears it
            case "organizerAreaId":
                if (value.ValueKind == JsonValueKind.Null) { p.OrganizerAreaId = null; return (true, string.Empty); }
                if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var areaId)
                    && await IsKnownOrganizerAreaAsync(areaId))
                {
                    p.OrganizerAreaId = areaId;
                    return (true, string.Empty);
                }
                return (false, "Unknown organizer area");

            // The previous system "Intet scenarie/brætspil" clears it
            // "Skabelon:" in the IDkort box (the previous system "participant-template", ParticipantModel::updateParticipantIdTemplate):
            // null or 0 ("Default") removes the participant's own template
            case "idCardTemplateId":
                if (value.ValueKind == JsonValueKind.Null || (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var none) && none == 0))
                {
                    p.IdCardTemplateId = null;
                    return (true, string.Empty);
                }
                if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var templateId)
                    && await _db.IdCardTemplates.AnyAsync(t => t.Id == templateId))
                {
                    p.IdCardTemplateId = templateId;
                    return (true, string.Empty);
                }
                return (false, "Unknown ID card template");

            case "gameActivityId":
                if (value.ValueKind == JsonValueKind.Null) { p.GameActivityId = null; return (true, string.Empty); }
                if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var gameId)
                    && await IsKnownGameAsync(gameId))
                {
                    p.GameActivityId = gameId;
                    return (true, string.Empty);
                }
                return (false, "Unknown scenario or board game");

            default:
                return (false, "Unknown field");
        }
    }

    private static (bool IsValid, string Error) SetText(JsonElement value, int? maxLength, Action<string> set)
    {
        if (value.ValueKind != JsonValueKind.String) return (false, "Value must be a text");
        var text = value.GetString()!;
        if (maxLength != null && text.Length > maxLength) return (false, $"Value can be at most {maxLength} characters");
        set(text);
        return (true, string.Empty);
    }

    private static (bool IsValid, string Error) SetBool(JsonElement value, Action<bool> set)
    {
        if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return (false, "Value must be true or false");
        set(value.GetBoolean());
        return (true, string.Empty);
    }

    private static (bool IsValid, string Error) SetInt(JsonElement value, int min, int max, Action<int> set)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var number)) return (false, "Value must be a whole number");
        if (number < min || number > max) return (false, $"Value must be between {min} and {max}");
        set(number);
        return (true, string.Empty);
    }

    private static (bool IsValid, string Error) SetOptionalInt(JsonElement value, int min, int max, Action<int?> set)
    {
        if (value.ValueKind == JsonValueKind.Null) { set(null); return (true, string.Empty); }
        return SetInt(value, min, max, v => set(v));
    }

    private async Task<Participant?> LoadAsync(int id) =>
        await _db.Participants
            .AsNoTracking()
            .Include(p => p.Category)
            .Include(p => p.Country)
            .Include(p => p.OrganizerArea)
            .Include(p => p.GameActivity)
            .FirstOrDefaultAsync(p => p.Id == id);

    // The Indgang/Mad box's tickets: the participant's tickets in ticket type id order
    // (DeltagereIndgang::getDeltagerIndgang)
    private async Task<IReadOnlyList<ParticipantTicketDto>> LoadTicketsAsync(int participantId)
    {
        var types = await _db.ParticipantTickets
            .AsNoTracking()
            .Where(t => t.ParticipantId == participantId)
            .OrderBy(t => t.TicketTypeId)
            .Select(t => t.TicketType)
            .ToListAsync();

        return types
            .Select(t => new ParticipantTicketDto(TicketLineOf(t.Kind), t.IsAllConvention, t.Day, t.Name))
            .ToList();
    }

    // The Wear box: the participant's orders in id order (see ParticipantWearOrderDto)
    private async Task<IReadOnlyList<ParticipantWearOrderDto>> LoadWearOrdersAsync(int participantId) =>
        (await WearOrderLoader.LoadAsync(_db.ParticipantWearOrders.Where(o => o.ParticipantId == participantId)))
            .Select(o => new ParticipantWearOrderDto(o.Amount, o.Name, o.Size, o.UnitPrice, o.IsReceived))
            .ToList();

    public static TicketLine TicketLineOf(TicketKind kind) => kind switch
    {
        _ when TicketKinds.IsEntrance(kind) => TicketLine.Entrance,
        TicketKind.Sleeping => TicketLine.Sleeping,
        _ => TicketLine.Other,
    };

    private async Task<ParticipantDto> ToDtoAsync(Participant p)
    {
        var dates = await ConventionOptions.ReadEffectiveAsync(_db, _convention, HttpContext?.RequestAborted ?? default);
        var canEdit = (await _authorization.AuthorizeAsync(User, "ParticipantManagement")).Succeeded;
        var previousId = await _db.Participants.Where(o => o.Id < p.Id).OrderByDescending(o => o.Id).Select(o => (int?)o.Id).FirstOrDefaultAsync();
        var nextId = await _db.Participants.Where(o => o.Id > p.Id).OrderBy(o => o.Id).Select(o => (int?)o.Id).FirstOrDefaultAsync();

        var details = canEdit
            ? new ParticipantDetailsDto(
                p.OrganizerAreaId,
                p.OrganizerArea?.NameDanish,
                p.IsAuthorOrDesigner,
                p.GameActivityId,
                p.GameActivity?.Title,
                p.ExtraVouchers,
                p.ActivityLanguages,
                p.SleepingAreas,
                p.DesiredHeroTasks,
                p.DesiredActivities,
                p.SuperGameMaster,
                p.MaxGameMasterRuns,
                p.JuniorGameMaster,
                p.SuperRulesGuide,
                p.MaxRulesGuideGames,
                p.SuperHero,
                p.SetupHelpMonday,
                p.SetupHelpTuesday,
                p.FinancialSupport,
                p.IsAnnulled,
                p.IsActivityLocked,
                p.SignedUpAt,
                ParticipantRules.IsLateSignup(p.SignedUpAt, dates.SignupEnd),
                p.CheckedInAt,
                p.YouthClub,
                p.PhotoConsent,
                p.AdminNote,
                p.MessageToParticipant,
                p.PaymentNote,
                p.CommentNote,
                p.HeroForceNote,
                p.JuniorContact,
                p.JuniorComment,
                p.SleepingNote,
                WearOrders: await LoadWearOrdersAsync(p.Id),
                Tickets: await LoadTicketsAsync(p.Id),
                Meals: await LoadMealsAsync(p.Id),
                // TODO when sleeping places are ported: load them here (see ParticipantSleepingPlaceDto)
                SleepingPlaces: null,
                IdCard: await LoadIdCardAsync(p))
            : null;

        // The previous system shows the boxes below the notes to everyone but its Read-only role, and to its "Read-only activity"
        // role: here, to participant editors and to users who may view activities
        var mayViewProgramme = canEdit || (await _authorization.AuthorizeAsync(User, "ActivityView")).Succeeded;
        var programme = mayViewProgramme
            ? new ParticipantProgrammeDto(
                await LoadActivitiesAsync(p),
                (await ParticipantSignupRows.LoadAsync(_db, p.Id)).Select(s => s.ToDto()).ToList(),
                // TODO when the hero force is ported: load the participant's shifts here (see ParticipantHeroTaskDto)
                HeroTasks: null,
                HeroSignups: (await ParticipantHeroAvailabilityController.LoadAsync(_db, p.Id))
                    .Select(a => new ParticipantHeroSignupDto(a.CategoryName, a.Date, HeroAvailabilityRules.HoursText(a.Period)))
                    .ToList())
            : null;

        return new ParticipantDto(
            p.Id,
            p.FirstName,
            p.LastName,
            p.Nickname,
            p.Email,
            p.PhoneNumber,
            p.AddressLine1,
            p.AddressLine2,
            p.ZipCode,
            p.City,
            p.CountryCode,
            p.Country?.NameDanish ?? string.Empty,
            p.BirthDate,
            ParticipantRules.IsUnder18(p.BirthDate, dates.Start),
            p.Pronouns,
            p.PreferredLanguage,
            p.CategoryId,
            p.Category?.Name ?? string.Empty,
            p.AmountPaid,
            p.CheckInBalance,
            previousId,
            nextId,
            canEdit,
            Price: await ParticipantPrices.LoadAsync(_db, p),
            programme,
            details,
            await _db.ParticipantBankPayments.AnyAsync(row => row.ParticipantId == p.Id));
    }

    private async Task<IReadOnlyList<ParticipantMealDto>> LoadMealsAsync(int participantId)
    {
        var orders = await _db.ParticipantFoods.AsNoTracking()
            .Where(order => order.ParticipantId == participantId && order.Quantity > 0)
            .OrderBy(order => order.Date).ThenBy(order => order.FoodType.Name)
            .Select(order => new
            {
                order.Date,
                order.FoodType.Name,
                order.FoodType.NameEnglish,
                order.Quantity,
                HandedOut = order.Handouts.Count(handout => handout.UndoneAt == null)
            })
            .ToListAsync();
        return orders.Select(order => new ParticipantMealDto(order.Date, order.Name, order.Quantity == order.HandedOut,
            order.Quantity, order.HandedOut, order.NameEnglish)).ToArray();
    }

    // The IDkort box (the previous system ParticipantController::visDeltager: fetchCroppedPhoto, getParticipantIdTemplate and
    // getCategoryIdTemplate). The photo's address carries its upload time, so the page shows a new photo at once.
    private async Task<ParticipantIdCardDto> LoadIdCardAsync(Participant p)
    {
        var photoUpdatedAt = await _db.ParticipantPhotos
            .AsNoTracking()
            .Where(photo => photo.ParticipantId == p.Id)
            .Select(photo => (DateTime?)photo.UpdatedAt)
            .FirstOrDefaultAsync();
        var categoryTemplateId = await _db.ParticipantCategories
            .AsNoTracking()
            .Where(c => c.Id == p.CategoryId)
            .Select(c => c.IdCardTemplateId)
            .FirstOrDefaultAsync();
        var names = await _db.IdCardTemplates
            .AsNoTracking()
            .Where(t => t.Id == p.IdCardTemplateId || t.Id == categoryTemplateId)
            .ToDictionaryAsync(t => t.Id, t => t.Name);

        return new ParticipantIdCardDto(
            photoUpdatedAt is DateTime updated ? $"/api/participants/{p.Id}/photo/cropped?v={updated.Ticks}" : null,
            p.IdCardTemplateId,
            p.IdCardTemplateId is int own ? names.GetValueOrDefault(own) : null,
            categoryTemplateId is int category ? names.GetValueOrDefault(category) : null);
    }

    // The Aktiviteter box: the previous system Deltagere::getPladser (see ParticipantSpots.LoadAsync)
    private async Task<IReadOnlyList<ParticipantActivityDto>> LoadActivitiesAsync(Participant p) =>
        (await ParticipantSpots.LoadAsync(_db, p))
            .Select(s => new ParticipantActivityDto(
                s.ActivityId, s.Title, s.Start, s.End, s.Role, s.RunId, s.RunNumber, s.RoomName, s.RoomLocation))
            .ToList();

    private string? CurrentUserId() => User?.FindFirstValue(ClaimTypes.NameIdentifier);
}
