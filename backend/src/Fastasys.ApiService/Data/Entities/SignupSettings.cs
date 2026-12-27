using Fastasys.ApiService.Modules.Signup.Contracts;
using System.ComponentModel.DataAnnotations.Schema;

namespace Fastasys.ApiService.Data.Entities;

/// <summary>
/// The signup calendar settings, stored as a single row. See SignupOpeningRules.
/// </summary>
[Table("signup_settings")]
public class SignupSettings
{
    public const int SingletonId = 1;
    public int Id { get; set; } = SingletonId;

    // Legacy armed schedule flag, read only to preserve the state of existing deployments.
    public bool IsOpen { get; set; }

    // Zero retains the deployment defaults. Once edited, null is an explicit unset value.
    public int DatesRevision { get; set; }
    // Previous date-only field retained for upgrade compatibility. New edits save a local timestamp instead.
    public DateOnly? SignupStart { get; set; }
    public DateTime? SignupStartLocal { get; set; }
    public DateOnly? SignupEnd { get; set; }
    public DateTime? JuniorSignupStart { get; set; }
    public DateOnly? ConventionStart { get; set; }
    public DateOnly? ConventionEnd { get; set; }
    public DateOnly? PayByDay { get; set; }
}
