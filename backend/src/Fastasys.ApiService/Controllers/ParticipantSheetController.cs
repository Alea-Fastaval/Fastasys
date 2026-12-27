using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Controllers;

public record ParticipantSheetDto(
    string DisplayName,
    string MessageToParticipant,
    bool IsBasedOnStaffCheckIn,
    IReadOnlyList<SheetActivityDto> Activities,
    IReadOnlyList<SheetHeroShiftDto> HeroShifts,
    IReadOnlyList<SheetTicketDto> Tickets,
    IReadOnlyList<LodgingNight> Lodging,
    IReadOnlyList<SheetMealDto> Meals,
    IReadOnlyList<SheetWearDto> Wear);

public record SheetActivityDto(string Title, string TitleEnglish, RunSeatRole Role, int RunNumber,
    DateTime StartsAt, DateTime EndsAt, string? MeetingRoom, string RunRoom);

public record SheetHeroShiftDto(string Title, DateTime StartsAt, DateTime EndsAt);

public record SheetTicketDto(string Name, string Group, DateOnly Day, bool IsAllConvention);

public record SheetMealDto(string Name, string NameEnglish, DateOnly Day, int Quantity,
    IReadOnlyList<SheetServingDto> ServingWindows);

public record SheetServingDto(TimeOnly StartsAt, TimeOnly EndsAt);

public record SheetWearDto(string Name, string NameEnglish, int Quantity, IReadOnlyList<SheetWearVariantDto> Variants);

public record SheetWearVariantDto(string Name, string NameEnglish);

// The previous system ParticipantController::showSignupDetails and participant/external.phtml: use current allocations, not
// registration wishes. This first slice is a staff preview only; no public authentication or sending.
[ApiController]
[Authorize(Policy = "ParticipantManagement")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/participants/{participantId:int}/sheet")]
public class ParticipantSheetController(FastasysDbContext db, IOptions<ConventionOptions> convention, ITicketLodgingFacts ticketFacts) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ParticipantSheetDto>> Get(int participantId, CancellationToken ct)
    {
        var participant = await db.Participants.AsNoTracking()
            .Where(p => p.Id == participantId && !p.IsAnnulled)
            .Select(p => new
            {
                p.FirstName,
                p.LastName,
                p.Nickname,
                p.MessageToParticipant,
                HasConfirmedSignup = db.SignupSubmissions.Any(s => s.ParticipantId == p.Id && s.ConfirmedAt != null),
                // A recorded staff check-in is evidence of attendance, not proof of signup. A linked draft
                // without a confirmation cannot take the fallback, and check-in undo removes eligibility.
                IsEligibleByStaffCheckIn = p.CheckedInAt != null &&
                    !db.SignupSubmissions.Any(s => s.ParticipantId == p.Id),
            })
            .Where(p => p.HasConfirmedSignup || p.IsEligibleByStaffCheckIn)
            .SingleOrDefaultAsync(ct);

        if (participant is null) return NotFound();

        var activityRows = await db.RunSeats.AsNoTracking()
            .Where(seat => seat.ParticipantId == participantId && seat.Run.Schedule.CancelledAt == null)
            .Select(seat => new
            {
                seat.Run.Schedule.Activity.Title,
                seat.Run.Schedule.Activity.TitleEnglish,
                seat.Role,
                seat.Run.Number,
                seat.RunId,
                seat.SeatNumber,
                seat.Run.Schedule.StartTime,
                seat.Run.Schedule.EndTime,
                MeetingRoom = seat.Run.Schedule.Room == null ? null : seat.Run.Schedule.Room.Name,
                RunRoom = seat.Run.Room.Name,
                Blocks = seat.Run.Schedule.AdditionalBlocks.Select(block => new
                {
                    block.StartTime,
                    block.EndTime,
                    Room = block.Room == null ? null : block.Room.Name
                }).ToList(),
            })
            .ToListAsync(ct);
        var activities = activityRows.SelectMany(row => row.Blocks.Select(block => new SheetActivityDto(
                row.Title, row.TitleEnglish, row.Role, row.Number, block.StartTime, block.EndTime, null, block.Room ?? row.RunRoom))
            .Prepend(new SheetActivityDto(row.Title, row.TitleEnglish, row.Role, row.Number, row.StartTime, row.EndTime,
                row.MeetingRoom, row.RunRoom))
            .Select(activity => (activity, row.RunId, row.SeatNumber)))
            .OrderBy(row => row.activity.StartsAt).ThenBy(row => row.RunId).ThenBy(row => row.SeatNumber)
            .Select(row => row.activity).ToList();

        var heroShifts = await db.HeroForceShiftParticipants.AsNoTracking()
            .Where(assignment => assignment.ParticipantId == participantId)
            .OrderBy(assignment => assignment.Shift.StartTime).ThenBy(assignment => assignment.ShiftId)
            .Select(assignment => new SheetHeroShiftDto(assignment.Shift.Title, assignment.Shift.StartTime, assignment.Shift.EndTime))
            .ToListAsync(ct);

        var ticketRows = await db.ParticipantTickets.AsNoTracking()
            .Where(ticket => ticket.ParticipantId == participantId)
            .OrderBy(ticket => ticket.TicketType.Day).ThenBy(ticket => ticket.TicketType.Name).ThenBy(ticket => ticket.TicketTypeId)
            .Select(ticket => new { ticket.TicketType.Name, ticket.TicketType.Kind, ticket.TicketType.Day, ticket.TicketType.IsAllConvention })
            .ToListAsync(ct);
        var tickets = ticketRows.Select(ticket => new SheetTicketDto(ticket.Name,
            TicketKinds.IsEntrance(ticket.Kind) ? "entrance" : ticket.Kind == TicketKind.Sleeping ? "sleeping" : "other",
            ticket.Day, ticket.IsAllConvention)).ToArray();

        var calendar = await LodgingPlanner.ReadCalendar(db, ticketFacts, convention.Value, ct);
        var lodging = await LodgingPlanner.AssignedRooms(db, ticketFacts, calendar, participantId, ct);
        var meals = await LoadMeals(participantId, ct);
        var wear = await db.ParticipantWearOrders.AsNoTracking()
            .Where(order => order.ParticipantId == participantId)
            .OrderBy(order => order.WearPrice.WearType.Position).ThenBy(order => order.Id)
            .Select(order => new SheetWearDto(order.WearPrice.WearType.NameDanish, order.WearPrice.WearType.NameEnglish, order.Amount,
                order.Attributes.OrderBy(a => a.Attribute.Kind).ThenBy(a => a.Attribute.Position).ThenBy(a => a.AttributeId)
                    .Select(a => new SheetWearVariantDto(a.Attribute.NameDanish, a.Attribute.NameEnglish)).ToArray()))
            .ToListAsync(ct);

        return new ParticipantSheetDto(Participant.DisplayName(participant.FirstName, participant.LastName, participant.Nickname),
            participant.MessageToParticipant, !participant.HasConfirmedSignup, activities, heroShifts, tickets, lodging, meals, wear);
    }

    private async Task<IReadOnlyList<SheetMealDto>> LoadMeals(int participantId, CancellationToken ct)
    {
        var orders = await db.ParticipantFoods.AsNoTracking()
            .Where(order => order.ParticipantId == participantId && order.Quantity > 0)
            .OrderBy(order => order.Date).ThenBy(order => order.FoodType.Name).ThenBy(order => order.FoodTypeId)
            .Select(order => new { order.Date, order.FoodTypeId, order.FoodType.Name, order.FoodType.NameEnglish, order.Quantity })
            .ToListAsync(ct);
        if (orders.Count == 0) return [];

        // FoodOrders.ForServing matches the stored UTC-midnight day and the dishes explicitly covered by that
        // serving. A window is a published time when the dish is served, not an individual handout or time slot.
        var days = orders.Select(order => DateOnly.FromDateTime(order.Date)).Distinct().ToArray();
        var servingRows = await db.FoodServings.AsNoTracking()
            .Where(serving => days.Contains(serving.Date))
            .OrderBy(serving => serving.StartsAt).ThenBy(serving => serving.Id)
            .Select(serving => new
            {
                serving.Date,
                serving.StartsAt,
                serving.EndsAt,
                FoodTypeIds = serving.FoodTypes.Select(food => food.Id).ToArray()
            })
            .ToListAsync(ct);

        return orders.Select(order =>
        {
            var day = DateOnly.FromDateTime(order.Date);
            return new SheetMealDto(order.Name, order.NameEnglish, day, order.Quantity,
                servingRows.Where(serving => serving.Date == day && serving.FoodTypeIds.Contains(order.FoodTypeId))
                    .Select(serving => new SheetServingDto(serving.StartsAt, serving.EndsAt)).ToArray());
        }).ToArray();
    }
}
