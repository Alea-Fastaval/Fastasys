namespace Fastasys.ApiService.Modules.Signup.Forms;

// The host supplies the cross-module check and mutation lease. Signup owns its settings writes.
public interface IJuniorSignupSettingsGuard
{
    Task<IAsyncDisposable?> AcquireWriteLeaseAsync(CancellationToken ct);
    Task<bool> HasDaySensitiveSchedulesAsync(CancellationToken ct);
    Task<bool> PreservesConfiguredGroupDaysAsync(DateOnly? start, DateOnly? end, CancellationToken ct);
}
