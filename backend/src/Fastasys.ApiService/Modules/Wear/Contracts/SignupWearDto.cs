using System.Text.Json.Serialization;

namespace Fastasys.ApiService.Modules.Wear.Contracts;

// A wear type in the signup (the previous system getWear). MaxOrder 0 means the signup's default.
public record SignupWearDto(
    int Id,
    WearSignupTexts Name,
    WearSignupTexts Description,
    int Position,
    IReadOnlyList<SignupWearPriceDto> Prices,
    int MaxOrder,
    bool IsRequired,
    IReadOnlyList<SignupWearVariantDto> Variants,
    IReadOnlyList<SignupWearImageDto> Images
);

public record SignupWearPriceDto(int ParticipantCategoryId, int Price);

// A variant: its attributes by kind, in the previous system's order (model, design, color, size)
public record SignupWearVariantDto(int Variant, IReadOnlyList<SignupWearAttributeKindDto> Kinds);

public record SignupWearAttributeKindDto(WearAttributeKind Kind, IReadOnlyList<SignupWearAttributeDto> Attributes);

public record SignupWearAttributeDto(int Id, WearSignupTexts Name, int Position);

// An image of a wear type, read from api/signup/wear-images/{id}: for all of it, and/or for the listed attributes
public record SignupWearImageDto(int Id, bool IsForAll, IReadOnlyList<int> AttributeIds);

public sealed record WearSignupTexts(
    [property: JsonPropertyName("en")] string? English,
    [property: JsonPropertyName("da")] string? Danish);
public sealed record WearSignupImage(byte[] Data, string ContentType);
