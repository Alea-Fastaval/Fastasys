namespace Fastasys.ApiService.Modules.Signup.Public;

public enum SignupOperationStatus { Success, Invalid, Forbidden, Unauthorized, Missing, Conflict, Throttled }

public sealed record SignupOperationResult<T>(SignupOperationStatus Status, T? Value = default, string? Message = null);
