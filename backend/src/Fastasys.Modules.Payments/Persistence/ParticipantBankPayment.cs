using System.ComponentModel.DataAnnotations.Schema;

namespace Fastasys.Modules.Payments.Persistence;

[Table("participant_bank_payments")]
internal sealed class ParticipantBankPayment
{
    public int Id { get; set; }
    public int ParticipantId { get; set; }
    public int FestivalYear { get; set; }
    public DateOnly BookingDate { get; set; }
    public string BankReference { get; set; } = "";
    public string NormalizedReference { get; set; } = "";
    public int Amount { get; set; }
    public decimal BankFee { get; set; }
    public string? Note { get; set; }
    public int RecordedBy { get; set; }
    public DateTime RecordedAt { get; set; }
    public int? ReversedBy { get; set; }
    public DateTime? ReversedAt { get; set; }
    public string? ReversalReason { get; set; }
}
