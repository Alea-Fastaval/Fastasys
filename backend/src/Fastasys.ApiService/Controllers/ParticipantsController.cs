using Fastasys.ApiService.Conventions;
using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Lodging.Contracts;
using Fastasys.ApiService.Modules.Wear.Contracts;
using System.Globalization;
using System.Security.Claims;
using System.Text.Json.Serialization;
using System.Text.Json;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Participants.Profile;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Services;
using Fastasys.ApiService.Security;
using Fastasys.ApiService.ReadProjections.Signup;
using Fastasys.ApiService.Modules.Signup.JuniorWaitlist;
using Fastasys.ApiService.Workflows.Participants;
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
    bool HasAuditedPayments = false,
    bool CanOfferJuniorPlace = false,
    bool CanWithdrawJuniorPlace = false,
    bool CanRevokeSignupAccess = false
);

// The two rows of boxes below the notes on the previous system participant page (visdeltager.phtml, .middleboxes): Aktiviteter
// next to Heltestyrke, Opgaver, and Aktivitetstilmeldinger next to Heltestyrken, Tilmeldinger. The previous system shows or hides
// them together: to everyone but its Read-only role, and not in "Betalings mode".
public record ParticipantProgrammeDto(
    // The Aktiviteter box: the participant's seats on runs and, for board game designers, their designer rows
    IReadOnlyList<ParticipantActivityDto> Activities,
    // The Aktivitetstilmeldinger box: the participant's signup wishes, by the schedule's start
    IReadOnlyList<ParticipantActivitySignupDto> ActivitySignups,
    // The Heltestyrke, Opgaver box: actual allocated shifts.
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
public record ParticipantHeroTaskDto(string Name, int ParticipantCount, int Capacity, DateTime Start, DateTime End, DateTime? Arrival, string MeetingPlace);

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


public record CountryDto(string Code, string NameDanish, string NameEnglish);

public record GameOptionDto(int Id, string Title, string TitleEnglish);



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
    private const string NotFoundMessage = "Participant not found";

    // A URL can only hold so many searches; this is far more than anyone combines by hand
    private const int MaxSearchSteps = 20;

    private readonly FastasysDbContext _db;
    private readonly IAuthorizationService _authorization;
    private readonly ILogger<ParticipantsController> _logger;
    private readonly ConventionOptions _convention;
    private readonly SaveParticipant _saveParticipant;
    private readonly DeleteParticipant _deleteParticipant;
    private readonly IPaymentPriceFacts _priceFacts;
    private readonly IPaymentLedgerFacts _payments;
    private readonly IOrganizerAreaFacts _areaFacts;
    private readonly ILodgingReadFacts _lodgingFacts;
    private readonly IWearOrderFacts _wearFacts;
    private readonly IHeroAvailabilityFacts _heroFacts;
    private readonly IActivityProgrammeFacts _programmeFacts;
    private readonly IHeroShiftFacts _heroShifts;

    public ParticipantsController(
        FastasysDbContext db,
        IAuthorizationService authorization,
        ILogger<ParticipantsController> logger,
        IOptions<ConventionOptions> convention,
        SaveParticipant saveParticipant, DeleteParticipant deleteParticipant, IPaymentPriceFacts priceFacts, ILodgingReadFacts lodgingFacts, IPaymentLedgerFacts payments, IWearOrderFacts wearFacts, IOrganizerAreaFacts areaFacts, IHeroAvailabilityFacts heroFacts, IActivityProgrammeFacts programmeFacts, IHeroShiftFacts heroShifts)
    {
        _db = db;
        _authorization = authorization;
        _logger = logger;
        _convention = convention.Value;
        _saveParticipant = saveParticipant;
        _deleteParticipant = deleteParticipant;
        _priceFacts = priceFacts;
        _lodgingFacts = lodgingFacts;
        _payments = payments;
        _areaFacts = areaFacts;
        _wearFacts = wearFacts;
        _heroFacts = heroFacts;
        _programmeFacts = programmeFacts;
        _heroShifts = heroShifts;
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

        // The default table and local lookup need only these seven scalar values.
        // Do not load unrelated tickets, availability, notes or activity descriptions.
        if (steps.Count == 0 && columns.All(c => c is "category" or "email" or "nickname" or "phoneNumber"))
        {
            var compact = await _db.Participants.AsNoTracking().OrderBy(p => p.Id)
                .Select(p => new
                {
                    p.Id,
                    p.FirstName,
                    p.LastName,
                    CategoryName = p.Category == null ? null : p.Category.Name,
                    p.Email,
                    p.Nickname,
                    p.PhoneNumber,
                })
                .ToListAsync(ct);
            var requested = columns.Distinct().ToArray();
            var compactRows = compact.Select(p => new ParticipantRowDto(
                p.Id, p.FirstName + " " + p.LastName,
                requested.ToDictionary(c => c, c => (object?)(c switch
                {
                    "category" => p.CategoryName,
                    "email" => p.Email,
                    "nickname" => p.Nickname,
                    "phoneNumber" => p.PhoneNumber,
                    _ => null
                })))).ToList();
            return Ok(new ParticipantSearchResultDto(null, compactRows));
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
        var year = ConventionTime.DateFromUtc(DateTime.UtcNow).Year;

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

    private Task<Dictionary<LodgingSearchCriterion, HashSet<int>>> ReadLodgingMatches(LodgingSearchCriterion[] criteria, CancellationToken ct) =>
        _lodgingFacts.ReadMatchesAsync(criteria, ct);

    private Task<LodgingSearchOptionsDto> ReadLodgingOptions(CancellationToken ct) =>
        _lodgingFacts.ReadOptionsAsync(ct);

    [HttpGet("options")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<ParticipantOptionsDto>> GetOptions()
    {
        // Sorting by Danish name happens in the browser (the previous system: ORDER BY name_da COLLATE utf8mb4_danish_ci)
        var categories = await _db.ParticipantCategories.AsNoTracking().OrderBy(c => c.Id)
            .Select(c => new ParticipantCategoryDto(c.Id, c.Name)).ToListAsync();
        var areas = await _areaFacts.ReadActiveAsync(default);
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

    // Identity writes delegate to the participant-owned operation. The HTTP response is a joined read projection.
    [HttpPost]
    [Authorize(Policy = "ParticipantManagement")]
    public async Task<ActionResult<ParticipantDto>> Create([FromBody] CreateParticipantDto dto)
    {
        var result = await _saveParticipant.CreateAsync(dto);
        if (result.Outcome != ProfileWriteOutcome.Saved) return RefusedProfileWrite(result);
        _logger.LogInformation("Participant {ParticipantId} created by user {UserId}", result.Id, CurrentUserId());
        return CreatedAtAction(nameof(Get), new { id = result.Id }, await ToDtoAsync((await LoadAsync(result.Id))!));
    }

    [HttpPut("{id:int}")]
    [Authorize(Policy = "ParticipantManagement")]
    public async Task<ActionResult<ParticipantDto>> Update(int id, [FromBody] UpdateParticipantDto dto)
    {
        var result = await _saveParticipant.UpdateAsync(id, dto);
        if (result.Outcome != ProfileWriteOutcome.Saved) return RefusedProfileWrite(result);
        _logger.LogInformation("Participant {ParticipantId} updated by user {UserId}", id, CurrentUserId());
        return Ok(await ToDtoAsync((await LoadAsync(id))!));
    }

    [HttpPut("{id:int}/fields/{field}")]
    [Authorize(Policy = "ParticipantManagement")]
    public async Task<ActionResult<ParticipantDto>> UpdateField(int id, string field, [FromBody] UpdateParticipantFieldDto dto)
    {
        var result = await _saveParticipant.UpdateFieldAsync(id, field, dto.Value);
        if (result.Outcome != ProfileWriteOutcome.Saved) return RefusedProfileWrite(result);
        // The audit history already records approved field labels; never copy the raw route field into technical logs.
        _logger.LogInformation("Participant {ParticipantId} field updated by user {UserId}", id, CurrentUserId());
        return Ok(await ToDtoAsync((await LoadAsync(id))!));
    }

    private ActionResult RefusedProfileWrite(ProfileWriteResult result) => result.Outcome switch
    {
        ProfileWriteOutcome.NotFound => NotFound(new { message = result.Message }),
        ProfileWriteOutcome.Conflict => Conflict(new { message = result.Message }),
        _ => BadRequest(new { message = result.Message }),
    };

    // The previous system deltager/delete/:id: ("Slet for pokker"). The previous system only offers it for annulled participants; that is
    // now checked here too. Their seats on runs, their signup wishes, their tickets, their meals, their wear and their
    // hero force availability are removed with them, as in the previous system.
    [HttpDelete("{id:int}")]
    [Authorize(Policy = "ParticipantManagement")]
    public async Task<IActionResult> Delete(int id)
    {
        var result = await _deleteParticipant.ExecuteAsync(id);
        if (result.Outcome != ProfileWriteOutcome.Saved) return RefusedProfileWrite(result);

        _logger.LogInformation("Participant {ParticipantId} deleted by user {UserId}", id, CurrentUserId());

        return Ok(new { message = "Participant deleted successfully" });
    }

    // A participant id, or the id in a scanned badge (the previous system ParticipantModel::findDeltager)
    private static int? ToParticipantId(long input)
    {
        var text = input.ToString(CultureInfo.InvariantCulture);
        var fromBarcode = ParticipantBadge.IdFromBarcode(text, ConventionTime.DateFromUtc(DateTime.UtcNow).Year);
        var id = fromBarcode ?? input;
        return id is > 0 and <= int.MaxValue ? (int)id : null;
    }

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
        (await _wearFacts.ReadOrdersAsync(participantId))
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
                await _programmeFacts.ReadActivitiesAsync(new(p.Id, p.OrganizerAreaId, p.GameActivityId)),
                await _programmeFacts.ReadWishesAsync(p.Id),
                HeroTasks: (await _heroShifts.ReadParticipantShiftsAsync(p.Id, default))
                    .Select(shift => new ParticipantHeroTaskDto(shift.Title, shift.ParticipantCount, shift.Capacity, shift.Start, shift.End, shift.Arrival, shift.MeetingPlace)).ToArray(),
                HeroSignups: (await _heroFacts.ReadAsync(p.Id, default))
                    .Select(a => new ParticipantHeroSignupDto(a.CategoryName, a.Date, HeroPeriodHours.Text(a.Period)))
                    .ToList())
            : null;

        // The narrow offer permission exposes only the action flag, not the editor-only private detail boxes.
        var canManageJunior = p.CategoryId == ParticipantCategory.JuniorId && !p.IsAnnulled && p.CheckedInAt == null
            && (await _authorization.AuthorizeAsync(User, "JuniorWaitlistManagement")).Succeeded
            && await JuniorOfferAccess.CurrentActorAsync(_db, User, HttpContext?.RequestAborted ?? default) is not null;
        var canOfferJuniorPlace = canManageJunior
            && await _db.ParticipantTickets.CountAsync(t => t.ParticipantId == p.Id && t.TicketType.Kind == TicketKind.JuniorReserve) == 1
            && !await _db.ParticipantTickets.AnyAsync(t => t.ParticipantId == p.Id && t.TicketType.Kind == TicketKind.Junior);
        var canWithdrawJuniorPlace = canManageJunior
            && await _db.ParticipantTickets.CountAsync(t => t.ParticipantId == p.Id && t.TicketType.Kind == TicketKind.Junior) == 1
            && !await _db.ParticipantTickets.AnyAsync(t => t.ParticipantId == p.Id && t.TicketType.Kind == TicketKind.JuniorReserve)
            && await JuniorWaitlistWithdrawal.HasOfferHistoryAsync(_db, p.Id, HttpContext?.RequestAborted ?? default);

        var canRevokeSignupAccess = User?.IsInRole(RequireActiveAdminFilter.Role) == true
            && int.TryParse(CurrentUserId(), out var actor)
            && await RequireActiveAdminFilter.IsActiveAdminAsync(_db, actor, HttpContext?.RequestAborted ?? default);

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
            Price: await _priceFacts.ReadAsync(p.Id, p.OriginalPrice ?? 0, p.FinancialSupport, p.OrganizerAreaId, p.GameActivityId, default),
            programme,
            details,
            await _payments.HasAuditedPaymentsAsync(p.Id), canOfferJuniorPlace, canWithdrawJuniorPlace, canRevokeSignupAccess);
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

    private string? CurrentUserId() => User?.FindFirstValue(ClaimTypes.NameIdentifier);
}
