using Fastasys.ApiService.Modules.Wear.Contracts;
using Fastasys.ApiService.Data.Entities;

namespace Fastasys.ApiService.Data.Seed;

// The sizes the previous system's migration 1034-wear-variants.sql created, in its order (agreed 2026-11-26)
public static class WearSeed
{
    public static readonly WearAttribute[] Sizes = WearSizeSeed.Sizes.Select(row => new WearAttribute
    {
        Id = row.Id,
        Kind = WearAttributeKind.Size,
        NameDanish = row.Danish,
        NameEnglish = row.English,
        Position = row.Id,
    }).ToArray();
}
