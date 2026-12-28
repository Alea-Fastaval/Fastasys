namespace Fastasys.ApiService.Modules.Activities.Artwork;

public sealed record ActivityArtworkDto(
    string AltText, bool IsPublic, Guid Version, string ContentType, int Width, int Height
);

public sealed record ActivityArtworkImage(string ContentType, int Width, int Height, byte[] Bytes);
