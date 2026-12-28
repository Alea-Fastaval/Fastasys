using System.ComponentModel.DataAnnotations;

namespace Fastasys.ApiService.Modules.HeroForce.Coordination;

public sealed record StaffingRequestInput(
    int OrganizerAreaId,
    [Required, StringLength(120)] string Title,
    [Required, StringLength(500)] string Description,
    [Required, StringLength(120)] string MeetingPlace,
    DateTimeOffset Start,
    DateTimeOffset End,
    [Range(1, 200)] int RequestedParticipants,
    int Revision = 0);

public sealed record PlanStaffingRequest(int CategoryId, [Range(1, 200)] int Capacity, int Revision);
