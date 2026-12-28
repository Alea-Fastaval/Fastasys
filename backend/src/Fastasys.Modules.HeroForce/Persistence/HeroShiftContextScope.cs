using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;

namespace Fastasys.Modules.HeroForce.Persistence;

internal sealed class HeroShiftContextScope(IEnumerable<IInterceptor> interceptors)
{
    internal Task<HeroDbContext> EnlistAsync(IDbContextTransaction? transaction, CancellationToken ct)
    {
        if (transaction is null) throw new InvalidOperationException("Hero shift writes require the shared programme transaction.");
        return ModuleDbContexts.EnlistPostgresAsync<HeroDbContext>(transaction.GetDbTransaction(),
            options => new(new DbContextOptionsBuilder<HeroDbContext>(options).AddInterceptors(interceptors).Options), ct);
    }
}
