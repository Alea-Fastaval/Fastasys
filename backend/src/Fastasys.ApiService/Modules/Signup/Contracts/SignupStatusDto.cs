namespace Fastasys.ApiService.Modules.Signup.Contracts;

// Calendar dates are Danish dates. SignupOpensAt and JuniorSignupStart are UTC instants.
public record SignupStatusDto(
    bool IsSignupOpen,
    bool IsLateSignup,
    bool IsJuniorSignupOpen,
    DateOnly? SignupStart,
    DateOnly? SignupEnd,
    DateTime? JuniorSignupStart,
    DateOnly? ConventionStart,
    DateOnly? ConventionEnd,
    DateOnly? PayByDay,
    DateTime? SignupOpensAt = null,
    bool IsSignupFinished = false,
    bool PublicSignupReleased = false
);
