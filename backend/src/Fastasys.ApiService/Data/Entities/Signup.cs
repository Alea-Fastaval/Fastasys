namespace Fastasys.ApiService.Data.Entities;

public class SignupSubmission
{
    public int Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string FormDataJson { get; set; } = "{}";
    public DateTime SubmittedAt { get; set; } = DateTime.UtcNow;
    public bool IsConfirmed { get; set; }
    public string ConfirmationToken { get; set; } = Guid.NewGuid().ToString();
    public int? ParticipantId { get; set; }
    public virtual Participant? Participant { get; set; }
}
