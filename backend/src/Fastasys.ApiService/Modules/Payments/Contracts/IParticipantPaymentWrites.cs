namespace Fastasys.ApiService.Modules.Payments.Contracts;

public interface IParticipantPaymentWrites
{
    // Null checks whether the legacy edit is allowed without changing the amount.
    Task<bool> TryStageLegacyAmountAsync(int participantId, int? amount);
    Task<int> StageCheckInAsync(int participantId, decimal checkInTotal, DateOnly date, bool addPaymentNote, CancellationToken ct);
    Task<bool> StageUndoCheckInAsync(int participantId, CancellationToken ct);
}
