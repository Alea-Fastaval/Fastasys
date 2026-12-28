using Fastasys.ApiService.Modules.Activities.Contracts;

namespace Fastasys.Modules.Activities.Persistence;

internal sealed class ActivityReference
{
    public int Id { get; set; }
    public ActivityType Type { get; set; }
    public bool IsHidden { get; set; }
}
