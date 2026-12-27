namespace Fastasys.ApiService.Modules.Wear.Contracts;

public sealed record WearOrderFact(int Amount, string Name, string? Size, int UnitPrice, bool IsReceived);
public sealed record WearAccountingFact(string NameDanish, string NameEnglish, string Category, int Quantity, decimal Amount);
public sealed record WearParticipantCharge(int Id, decimal Amount);

public interface IWearOrderFacts
{
    Task<IReadOnlyList<WearOrderFact>> ReadOrdersAsync(int participantId);
    Task<decimal> ReadChargeAsync(int participantId);
    Task<IReadOnlyList<WearAccountingFact>> ReadAccountingAsync(CancellationToken ct);
    Task<IReadOnlyList<WearParticipantCharge>> ReadActiveChargesAsync(CancellationToken ct);
}
