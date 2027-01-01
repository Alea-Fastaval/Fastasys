using Fastasys.ApiService.Contracts;
using System.Data.Common;
using Fastasys.ApiService.Data.Entities;

namespace Fastasys.ApiService.Modules.Signup.Contracts;

// Narrow submission operations; confirmation and held intent share the existing checkout/registration transaction.
public interface ISignupSubmissionStore
{
    Task<int> CreateAsync(SignupSubmissionData submission, CancellationToken ct, DbTransaction? transaction = null);
    Task<IReadOnlyList<SignupSubmissionData>> ListPendingAsync(CancellationToken ct);
    Task<int> DeletePendingAsync(int? id, CancellationToken ct);
    Task<SignupSubmissionData?> ReadLockedAsync(string token, DbTransaction? transaction, CancellationToken ct);
    Task ConfirmAsync(SignupSubmissionData submission, SignupConfirmationMailIntentData? intent, DbTransaction? transaction, CancellationToken ct);
    Task<int> ClearAsync(DbTransaction? transaction, CancellationToken ct);
}
