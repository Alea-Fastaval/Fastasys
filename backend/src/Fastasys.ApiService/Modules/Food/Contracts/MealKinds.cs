using System.Text.Json.Serialization;

namespace Fastasys.ApiService.Modules.Food.Contracts;

[JsonConverter(typeof(JsonStringEnumConverter<MealPeriod>))]
public enum MealPeriod { Breakfast, Lunch, Dinner }

[JsonConverter(typeof(JsonStringEnumConverter<FoodDiet>))]
public enum FoodDiet { Standard, Vegetarian, Vegan }
