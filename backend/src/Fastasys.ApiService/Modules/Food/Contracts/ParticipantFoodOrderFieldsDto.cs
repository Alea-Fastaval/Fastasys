namespace Fastasys.ApiService.Modules.Food.Contracts;

// An order the participant should have: a dish on a day and its portions
public record ParticipantFoodOrderFieldsDto(int? FoodTypeId, DateOnly? Date, int? Quantity);
