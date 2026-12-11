using System.ComponentModel.DataAnnotations.Schema;

namespace Fastasys.ApiService.Data.Entities;

/// <summary>
/// The signup's manual switch, a single row (schema approved on 2026-11-24). It replaces the WordPress plugin's "åben"
/// setting: a person decides when the signup opens. See SignupOpeningRules.
/// </summary>
[Table("signup_settings")]
public class SignupSettings
{
    public const int SingletonId = 1;
    public int Id { get; set; } = SingletonId;

    // Closed until someone switches it on
    public bool IsOpen { get; set; }

    // Zero retains the deployment defaults. Once edited, null is an explicit unset value.
    public int DatesRevision { get; set; }
    public DateOnly? SignupStart { get; set; }
    public DateOnly? SignupEnd { get; set; }
    public DateTime? JuniorSignupStart { get; set; }
    public DateOnly? ConventionStart { get; set; }
    public DateOnly? ConventionEnd { get; set; }
    public DateOnly? PayByDay { get; set; }
}
