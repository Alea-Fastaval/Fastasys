namespace Fastasys.ApiService.Modules.Wear.Contracts;

// An order the participant should have. With an Id it is one of their orders, kept with its "Udleveret" and given the
// amount; without one it is new: a price of a wear type, an attribute of each kind of one of its variants, and an
// amount.
public record ParticipantWearOrderFieldsDto(int? Id, int? WearPriceId, IReadOnlyList<int>? AttributeIds, int? Amount);

// The page's "Opdater": the orders the participant should have
public record UpdateParticipantWearDto(IReadOnlyList<ParticipantWearOrderFieldsDto>? Orders);
