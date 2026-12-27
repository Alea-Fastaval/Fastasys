using Fastasys.ApiService.Modules.CheckIn.Contracts;

namespace Fastasys.Tests;

internal sealed class CheckInChangeSpy(Func<Task>? onPublish = null) : ICheckInChangePublisher
{
    public int Notifications { get; private set; }

    public async Task PublishAsync()
    {
        Notifications++;
        if (onPublish is not null) await onPublish();
    }
}
