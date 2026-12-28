using Fastasys.ApiService.Contracts;
namespace Fastasys.ApiService.Data.Entities;

// Host read projection of the durable, held mail intent owned by Signup.
public sealed class SignupConfirmationMailIntent : SignupConfirmationMailIntentData
{
    public SignupSubmission SignupSubmission { get; set; } = null!;
}
