using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.HeroForce.Contracts;

namespace Fastasys.ApiService.Data.Seed;

public static class HeroSeed
{
    public static readonly HeroTaskCategory[] Categories = HeroCategorySeed.Categories.Select(row => new HeroTaskCategory
    {
        Id = row.Id,
        NameDanish = row.Danish,
        NameEnglish = row.English,
    }).ToArray();
}
