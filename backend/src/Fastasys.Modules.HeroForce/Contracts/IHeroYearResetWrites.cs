using System.Data.Common;

namespace Fastasys.ApiService.Modules.HeroForce.Contracts;

public interface IHeroYearResetWrites
{
    Task ClearAssignmentsAsync(DbTransaction? transaction, CancellationToken ct);
}
