using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Controllers;

namespace Fastasys.ApiService.Security;

// Opt in only actions that read or compute without persisting or performing external actions.
// A new controller action is not automatically exposed in access preview.
internal static class AccessPreviewReads
{
    private static readonly HashSet<string> GetActions =
    [
        "AccountingOverviewController.Get",
        "ActivitiesController.Get",
        "ActivitiesController.GetAll",
        "ActivitiesController.GetSchedule",
        "ActivitiesController.GetSchedules",
        "ActivityArtworkController.Content",
        "ActivityArtworkController.Get",
        "ActivitySettingsController.Defaults",
        "ActivitySettingsController.Get",
        "ActivitySignupsController.Get",
        "AnnualCalendarController.List",
        "AuthController.GetCurrentUser",
        "BoardgamesController.GetAll",
        "BoardgamesController.GetLoans",
        "BoardgamesController.SearchBorrowers",
        "BoardgameVotingController.Results",
        "DashboardController.Get",
        "EmailTemplatesController.Get",
        "EmailTemplatesController.List",
        "FestivalBudgetController.Get",
        "FestivalBudgetController.List",
        "FestivalEconomyOverviewController.Get",
        "FestivalEconomyOverviewController.ScenarioBaseline",
        "FestivalReceiptsController.BudgetLines",
        "FestivalReceiptsController.Download",
        "FestivalReceiptsController.List",
        "FoodController.GetAllCounts",
        "FoodController.GetCounts",
        "FoodController.GetServings",
        "FoodController.GetTypes",
        "FoodOperationsController.GetOffers",
        "FoodOperationsController.GetParticipant",
        "HeroCoordinationController.Overview",
        "HeroForceController.GetCategories",
        "HeroForceController.GetShifts",
        "IdCardTemplatesController.Get",
        "IdCardTemplatesController.GetAll",
        "IdCardTemplatesController.GetBackground",
        "IdCardTemplatesController.GetCategories",
        "IdCardsController.Get",
        "LodgingController.GetConflicts",
        "LodgingController.GetPlanner",
        "NewslettersController.GetNewsletters",
        "NotificationsController.GetSentEmails",
        "NotificationsController.GetSentSms",
        "OrganizerAreasController.List",
        "OrganizerAreasController.People",
        "OrganizerDirectoryController.List",
        "OutstandingPaymentsController.Get",
        "ParticipantBankPaymentsController.List",
        "ParticipantFoodController.Get",
        "ParticipantHeroAvailabilityController.Get",
        "ParticipantPhotoController.GetCropped",
        "ParticipantPhotoController.GetOriginal",
        "ParticipantSeatsController.Get",
        "ParticipantSheetController.Get",
        "ParticipantSignupsController.Get",
        "ParticipantTicketsController.Get",
        "ParticipantWearController.Get",
        "ParticipantsController.Get",
        "ParticipantsController.GetAll",
        "ParticipantsController.GetOptions",
        "ProfileController.Get",
        "PublicAnnualCalendarController.List",
        "RoomAttachmentsController.Download",
        "RoomAttachmentsController.List",
        "RoomAttributesController.GetDefinitions",
        "RoomsController.GetBookingOptions",
        "RoomsController.GetRoom",
        "RoomsController.GetRoomActivities",
        "RoomsController.GetRooms",
        "RoomUsageController.Get",
        "RoomUsageController.GetBooking",
        "RunsController.Get",
        "RunsController.GetAll",
        "RunsController.GetAvailableRooms",
        "SalesOutletsController.Get",
        "SalesOutletsController.List",
        "SalesOutletsController.MemberCandidates",
        "SalesOutletsController.Members",
        "SalesOutletsController.Products",
        "ScenarioVotingController.Results",
        "ScenarioVotingController.Sessions",
        "SignupController.GetActivities",
        "SignupController.GetConfig",
        "SignupController.GetConfigList",
        "SignupController.GetFood",
        "SignupController.GetPage",
        "SignupController.GetPages",
        "SignupController.GetWear",
        "SignupController.GetWearImage",
        "SignupFormController.GetConfig",
        "SignupFormController.GetConfigModule",
        "SignupFormController.GetPage",
        "SignupFormController.GetPages",
        "SignupFormController.GetPreview",
        "SignupConfirmationResendController.Status",
        "SignupSettingsController.Get",
        "SignupStatusController.Get",
        "SignupSubmissionsController.GetAll",
        "TicketCategoriesController.GetAll",
        "TicketTypesController.Get",
        "TicketTypesController.GetAll",
        "TicketTypesController.GetStats",
        "TicketsController.GetTickets",
        "UsersController.GetAll",
        "UsersController.GetById",
        "UsersController.GetPrivileges",
        "UsersController.GetRoles",
        "VenueRoomMapsController.Get",
        "VenueRoomMapsController.Image",
        "WearAttributesController.GetAll",
        "WearImagesController.GetAll",
        "WearImagesController.GetFile",
        "WearOrdersController.GetAll",
        "WearOrdersController.GetBreakdown",
        "WearOrdersController.GetByType",
        "WearTypesController.Get",
        "WearTypesController.GetAll",
        "WearTypesController.GetCategories",
    ];

    private static readonly HashSet<string> PostQueries =
    [
        "EmailTemplatesController.Preview",
        "ParticipantsController.Search",
        "SignupController.Quote",
        "StaffSignupReviewController.Review",
    ];

    public static bool Allows(HttpContext http)
    {
        var endpoint = http.GetEndpoint();
        if (endpoint?.Metadata.GetMetadata<ControllerActionDescriptor>() is not { } action ||
            endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
                .Any(policy => !string.IsNullOrWhiteSpace(policy.AuthenticationSchemes)))
            return false;

        var key = $"{action.ControllerTypeInfo.Name}.{action.MethodInfo.Name}";
        return HttpMethods.IsGet(http.Request.Method) ? GetActions.Contains(key)
            : HttpMethods.IsPost(http.Request.Method) && PostQueries.Contains(key);
    }
}
