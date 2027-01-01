using Fastasys.ApiService.Modules.Food.Contracts;

namespace Fastasys.Modules.Food.Persistence;

internal sealed class FoodType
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

    public ICollection<ParticipantFood> ParticipantFoodOrders { get; set; } = new List<ParticipantFood>();
}

internal sealed class ParticipantFood
{
    public int ParticipantId { get; set; }
    public FoodParticipant Participant { get; set; } = null!;
    public int FoodTypeId { get; set; }
    public FoodType FoodType { get; set; } = null!;
    public DateTime Date { get; set; }
    public int Quantity { get; set; } = 1;

    public ICollection<FoodHandout> Handouts { get; set; } = new List<FoodHandout>();
    public ICollection<FoodOffer> Offers { get; set; } = new List<FoodOffer>();
}

// Times are local to the convention, in Europe/Copenhagen. A food order already identifies the day and dish.
internal sealed class FoodServing
{
    public int Id { get; set; }
    public DateOnly Date { get; set; }
    public MealPeriod MealPeriod { get; set; }
    public TimeOnly StartsAt { get; set; }
    public TimeOnly EndsAt { get; set; }
    public ICollection<FoodType> FoodTypes { get; set; } = new List<FoodType>();
}

internal sealed class FoodHandout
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

internal sealed class FoodOffer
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

internal sealed class FoodParticipant
{
    public int Id { get; set; }
    public bool IsAnnulled { get; set; }
}
