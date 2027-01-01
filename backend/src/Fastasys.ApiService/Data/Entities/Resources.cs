using Fastasys.ApiService.Modules.Food.Contracts;

namespace Fastasys.ApiService.Data.Entities;

public class Room
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;
    public int Capacity { get; set; }
    public bool IsBookable { get; set; } = true;
    public bool AllowsSleeping { get; set; }
    public int? SleepingCapacity { get; set; }
    public string? LodgingRoomType { get; set; }
    public bool IsDefaultLodgingRoom { get; set; }
    public string Description { get; set; } = string.Empty;

    public ICollection<RoomAttributeValue> Attributes { get; set; } = new List<RoomAttributeValue>();
    public virtual ICollection<Schedule> Schedules { get; set; } = new List<Schedule>();
}

public class FoodType
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string NameEnglish { get; set; } = string.Empty;
    public string DescriptionDanish { get; set; } = string.Empty;
    public string DescriptionEnglish { get; set; } = string.Empty;
    public bool IsOfferedInSignup { get; set; } = true;
    public decimal Price { get; set; }
    public bool IsActive { get; set; } = true;
    public MealPeriod? MealPeriod { get; set; }
    public FoodDiet? Diet { get; set; }

    public virtual ICollection<ParticipantFood> ParticipantFoodOrders { get; set; } = new List<ParticipantFood>();
}

public class ParticipantFood
{
    public int ParticipantId { get; set; }
    public virtual Participant Participant { get; set; } = null!;
    public int FoodTypeId { get; set; }
    public virtual FoodType FoodType { get; set; } = null!;
    public DateTime Date { get; set; }
    public int Quantity { get; set; } = 1;

    public ICollection<FoodHandout> Handouts { get; set; } = new List<FoodHandout>();
    public ICollection<FoodOffer> Offers { get; set; } = new List<FoodOffer>();
}
