using Fastasys.ApiService.Contracts;
using System.ComponentModel.DataAnnotations.Schema;

namespace Fastasys.ApiService.Data.Entities;

// Transitional host read projection. The Signup context owns all submission writes.
[Table("signup_submissions")]
public class SignupSubmission : SignupSubmissionData
{
    public virtual Participant? Participant { get; set; }
}
