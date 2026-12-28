using Fastasys.ApiService.Modules.Wear.Contracts;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace Fastasys.Modules.Wear.Persistence;

[Table("wear_types")]
internal sealed class WearType
{
    public const int MaxNameLength = 64;

    public int Id { get; set; }

    [MaxLength(MaxNameLength)]
    public string NameDanish { get; set; } = string.Empty;

    [MaxLength(MaxNameLength)]
    public string NameEnglish { get; set; } = string.Empty;

    public string DescriptionDanish { get; set; } = string.Empty;
    public string DescriptionEnglish { get; set; } = string.Empty;

    public int Position { get; set; }

    public int MaxOrder { get; set; }

    public bool IsRequired { get; set; }

    public ICollection<WearPrice> Prices { get; set; } = new List<WearPrice>();
    public ICollection<WearVariantAttribute> VariantAttributes { get; set; } = new List<WearVariantAttribute>();
    public ICollection<WearImageLink> ImageLinks { get; set; } = new List<WearImageLink>();
}

[Table("wear_prices")]
internal sealed class WearPrice
{
    public int Id { get; set; }

    public int WearTypeId { get; set; }
    public WearType WearType { get; set; } = null!;

    public int ParticipantCategoryId { get; set; }
    public WearCategoryReference ParticipantCategory { get; set; } = null!;

    public int Price { get; set; }
}

[Table("wear_attributes")]
internal sealed class WearAttribute
{
    public const int MaxNameLength = 64;

    public const int FirstNewId = 20;

    public int Id { get; set; }

    public WearAttributeKind Kind { get; set; }

    [MaxLength(MaxNameLength)]
    public string NameDanish { get; set; } = string.Empty;

    [MaxLength(MaxNameLength)]
    public string NameEnglish { get; set; } = string.Empty;

    public int Position { get; set; }
}

[Table("wear_variant_attributes")]
internal sealed class WearVariantAttribute
{
    public int WearTypeId { get; set; }
    public WearType WearType { get; set; } = null!;

    public int Variant { get; set; }

    public int AttributeId { get; set; }
    public WearAttribute Attribute { get; set; } = null!;
}

[Table("participant_wear_orders")]
internal sealed class ParticipantWearOrder
{
    public int Id { get; set; }

    public int ParticipantId { get; set; }
    public WearParticipantReference Participant { get; set; } = null!;

    public int WearPriceId { get; set; }
    public WearPrice WearPrice { get; set; } = null!;

    public int Amount { get; set; }

    public bool IsReceived { get; set; }

    public ICollection<ParticipantWearOrderAttribute> Attributes { get; set; } =
        new List<ParticipantWearOrderAttribute>();
}

[Table("participant_wear_order_attributes")]
internal sealed class ParticipantWearOrderAttribute
{
    public int OrderId { get; set; }
    public ParticipantWearOrder Order { get; set; } = null!;

    public int AttributeId { get; set; }
    public WearAttribute Attribute { get; set; } = null!;
}

[Table("wear_images")]
internal sealed class WearImage
{
    public const int MaxFileNameLength = 255;

    public int Id { get; set; }

    [MaxLength(MaxFileNameLength)]
    public string FileName { get; set; } = string.Empty;

    [MaxLength(100)]
    public string ContentType { get; set; } = string.Empty;

    public byte[] Data { get; set; } = [];
}

[Table("wear_image_links")]
internal sealed class WearImageLink
{
    public int Id { get; set; }

    public int WearImageId { get; set; }
    public WearImage WearImage { get; set; } = null!;

    public int WearTypeId { get; set; }
    public WearType WearType { get; set; } = null!;

    public int? AttributeId { get; set; }
    public WearAttribute? Attribute { get; set; }
}

internal sealed class WearCategoryReference
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

internal sealed class WearParticipantReference
{
    public int Id { get; set; }
}
