using System.ComponentModel.DataAnnotations.Schema;
using Fastasys.ApiService.Modules.Activities.Domain;

namespace Fastasys.ApiService.Data.Entities;

[Table("activity_settings")]
public class ActivitySettings
{
    public const int SingletonId = 1;
    public int Id { get; set; } = SingletonId;
    public int SmallKarma { get; set; } = KarmaRules.DefaultSmallKarma;
    public int MediumKarma { get; set; } = KarmaRules.DefaultMediumKarma;
    public int BigKarma { get; set; } = KarmaRules.DefaultBigKarma;
}
