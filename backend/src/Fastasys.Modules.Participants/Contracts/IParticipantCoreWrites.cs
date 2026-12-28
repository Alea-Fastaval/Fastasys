using Fastasys.ApiService.Contracts;
using System.Data.Common;

namespace Fastasys.ApiService.Modules.Participants.Contracts;

public enum ParticipantArrivalWriteOutcome { Saved, NotFound, AlreadyCheckedIn, CheckInChanged, PaymentChanged, Annulled }

public sealed record ParticipantArrivalMutation(int ParticipantId, int ExpectedAmountPaid, DateTime? ExpectedCheckedInAt,
    int AmountPaid, int? CheckInBalance, DateTime? CheckedInAt, DateTime UpdatedAt, string? AppendPaymentNote);

public sealed record ParticipantInsertResult(int Id, string Password, string PasswordHash);

public interface IParticipantCoreWrites
{
    Task<string?> RenewPasswordAsync(int id, CancellationToken ct);
    Task<ParticipantArrivalWriteOutcome> ApplyArrivalAsync(ParticipantArrivalMutation mutation, CancellationToken ct);
    Task ApplyPaymentBalanceAsync(int id, int expectedAmountPaid, DateTime? expectedCheckedInAt, int delta,
        DateTime now, DbTransaction transaction, CancellationToken ct);
    Task<ParticipantInsertResult> InsertSignupAsync(ParticipantProfileData input, DateTime now, DbTransaction? transaction, CancellationToken ct);
    Task ConfirmSignupAsync(int id, IReadOnlyDictionary<string, object?> fields, int expectedAmountPaid,
        DateTime? expectedCheckedInAt, DbTransaction? transaction, CancellationToken ct);
    Task RemoveAsync(int id, DbTransaction? transaction, CancellationToken ct);
    Task ClearAsync(DbTransaction? transaction, CancellationToken ct);
}
