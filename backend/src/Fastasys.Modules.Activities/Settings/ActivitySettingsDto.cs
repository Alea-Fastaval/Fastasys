using System.ComponentModel.DataAnnotations;

namespace Fastasys.ApiService.Modules.Activities.Settings;

public record ActivitySettingsDto
{
    [Range(0, 1000)]
    public required int SmallKarma { get; init; }

    [Range(0, 1000)]
    public required int MediumKarma { get; init; }

    [Range(0, 1000)]
    public required int BigKarma { get; init; }
}
