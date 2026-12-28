using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
using Fastasys.ApiService.Modules.Payments.Contracts;

namespace Fastasys.ApiService.Modules.Participants.Profile;

internal sealed class ProfileValidationFacts(IActivityGameLookup games, IOrganizerAreaFacts areas, IPaymentLedgerFacts payments) : IProfileValidationFacts
{
    public Task<bool> HasAuditedPaymentsAsync(int participantId) => payments.HasAuditedPaymentsAsync(participantId);
    public Task<bool> IsActiveOrganizerAreaAsync(int organizerAreaId) => areas.IsActiveAsync(organizerAreaId);
    public Task<bool> IsKnownGameAsync(int activityId) => games.IsScenarioOrBoardGameAsync(activityId);
}
