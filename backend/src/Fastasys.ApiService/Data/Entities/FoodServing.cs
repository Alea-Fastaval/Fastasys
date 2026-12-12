using System.Text.Json.Serialization;

namespace Fastasys.ApiService.Data.Entities;

[JsonConverter(typeof(JsonStringEnumConverter<MealPeriod>))]
public enum MealPeriod { Breakfast, Lunch, Dinner }

[JsonConverter(typeof(JsonStringEnumConverter<FoodDiet>))]
public enum FoodDiet { Standard, Vegetarian, Vegan }

// Times are local to the convention, in Europe/Copenhagen. A food order already identifies the day and dish.
public class FoodServing
{
    public int Id { get; set; }
    public DateOnly Date { get; set; }
    public MealPeriod MealPeriod { get; set; }
    public TimeOnly StartsAt { get; set; }
    public TimeOnly EndsAt { get; set; }
    public ICollection<FoodType> FoodTypes { get; set; } = new List<FoodType>();
}

public class FoodHandout
{
    public Guid Id { get; set; }
    public int ServingId { get; set; }
    public FoodServing Serving { get; set; } = null!;
    public int ParticipantId { get; set; }
    public int FoodTypeId { get; set; }
    public DateTime OrderDate { get; set; }
    public ParticipantFood Order { get; set; } = null!;
    public DateTime HandedOutAt { get; set; }
    public DateTime? UndoneAt { get; set; }
}

public class FoodOffer
{
    public Guid Id { get; set; }
    public int ServingId { get; set; }
    public FoodServing Serving { get; set; } = null!;
    public int ParticipantId { get; set; }
    public int FoodTypeId { get; set; }
    public DateTime OrderDate { get; set; }
    public ParticipantFood Order { get; set; } = null!;
    public DateTime OfferedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public int? BuyerId { get; set; }
}
