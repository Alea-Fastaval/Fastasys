using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Fastasys.ApiService.Contracts;

/// <summary>
/// A signup the public signup sent to api/signup/submit without errors, waiting to be confirmed (the previous system: the
/// signup/data/&lt;date&gt;-&lt;md5&gt;.json files). The previous system wrote every submit to a file named by the date and an md5 of
/// the data and kept it forever; a row here gets a random token and is kept until it is deleted by hand (agreed
/// 2026-11-24). The schema was approved on 2026-12-06.
/// </summary>
public class SignupSubmissionData
{
    // 32 random bytes as hex
    public const int TokenLength = 64;

    public int Id { get; set; }

    // The token the client confirms the signup with (the previous system: the hash)
    [MaxLength(TokenLength)]
    public string Token { get; set; } = string.Empty;

    // The signup as it was sent: {page: {key: value}}. "json" keeps the order of the keys.
    [Column(TypeName = "json")]
    public string Data { get; set; } = "{}";

    // Server-calculated values returned for explicit review. Older submissions have no review quote.
    public decimal? ReviewedTotal { get; set; }
    public int? ReviewedPaid { get; set; }

    // Server-only binding to the canonical confirmed revision and approved release at the time of review.
    [MaxLength(64)]
    public string? ReviewedContext { get; set; }

    // "da" or "en", the language the signup was made in
    [MaxLength(2)]
    public string Language { get; set; } = string.Empty;

    // The participant the signup was confirmed for, or the participant who edits their signup; null for a new one
    public int? ParticipantId { get; set; }

    // UTC
    public DateTime CreatedAt { get; set; }
    public DateTime? ConfirmedAt { get; set; }
}
