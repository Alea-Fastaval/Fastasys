using Microsoft.Extensions.Caching.Memory;

namespace Fastasys.ApiService.Modules.Signup.Review;

/// <summary>Bounded, process-local duplicate protection; never stores a draft, address or message.</summary>
public sealed class StaffPreviewMailAttempts : IDisposable
{
    private readonly MemoryCache attempts = new(new MemoryCacheOptions { SizeLimit = 4096 });
    private readonly object gate = new();

    public bool TryBegin(int staffId, Guid attemptId)
    {
        lock (gate)
        {
            if (attempts.TryGetValue((staffId, attemptId), out _) || attempts.TryGetValue(staffId, out _))
                return false;

            attempts.Set((staffId, attemptId), true, new MemoryCacheEntryOptions
            {
                Size = 1,
                AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(15),
            });
            attempts.Set(staffId, true, new MemoryCacheEntryOptions
            {
                Size = 1,
                AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(30),
            });
            return true;
        }
    }

    public void Dispose() => attempts.Dispose();
}
