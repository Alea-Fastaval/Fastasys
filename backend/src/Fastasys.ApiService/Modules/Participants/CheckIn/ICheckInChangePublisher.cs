namespace Fastasys.ApiService.Modules.Participants.CheckIn;

// A committed change makes the check-in read projection stale. No participant data goes over this port.
public interface ICheckInChangePublisher
{
    Task PublishAsync();
}
