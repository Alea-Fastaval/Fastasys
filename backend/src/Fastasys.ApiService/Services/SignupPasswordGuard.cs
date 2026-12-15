using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Services;

/// <summary>
/// The limit per IP address on wrong participant passwords in the public signup (load, and submit and confirm of an
/// edit), agreed 2026-12-06 with the participant's own lock (<see cref="ParticipantPasswords"/>). The previous system had no limit
/// (S1, S2). Only wrong passwords count, so a participant who edits their signup isn't stopped; an address that has
/// used up its wrong passwords can't try any password until the hour is over.
/// </summary>
public sealed class SignupPasswordGuard : IDisposable
{
    private readonly PartitionedRateLimiter<string> limiter;

    public SignupPasswordGuard(IOptions<SignupClientOptions> options)
    {
        var limit = options.Value.WrongPasswordsPerHour;
        limiter = PartitionedRateLimiter.Create<string, string>(address =>
            RateLimitPartition.GetFixedWindowLimiter(address, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limit,
                Window = TimeSpan.FromHours(1),
                QueueLimit = 0,
            })
        );
    }

    public bool IsBlocked(string address) => limiter.GetStatistics(address) is { CurrentAvailablePermits: <= 0 };

    public void CountWrong(string address)
    {
        using var lease = limiter.AttemptAcquire(address);
    }

    public void Dispose() => limiter.Dispose();
}
