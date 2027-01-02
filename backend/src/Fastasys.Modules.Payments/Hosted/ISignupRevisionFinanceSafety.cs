using System.Data.Common;

namespace Fastasys.ApiService.Modules.Payments.Contracts;

/// <summary>Conservative, read-only finance safety for explicitly reducing an existing signup.</summary>
public interface ISignupRevisionFinanceSafety
{
    Task<bool> CanReduceUnpaidSignupAsync(int participantId, DbTransaction? transaction, CancellationToken ct);
}
