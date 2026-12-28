using System.ComponentModel.DataAnnotations.Schema;
using Fastasys.ApiService.Modules.Activities.Domain;

namespace Fastasys.Modules.Activities.Persistence;

[Table("activity_settings")]
internal class ActivitySettings
{
    public const int SingletonId = 1;
    public int Id { get; set; } = SingletonId;
    public int SmallKarma { get; set; } = KarmaRules.DefaultSmallKarma;
    public int MediumKarma { get; set; } = KarmaRules.DefaultMediumKarma;
    public int BigKarma { get; set; } = KarmaRules.DefaultBigKarma;
}
