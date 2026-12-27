using System.Text.Json.Nodes;

namespace Fastasys.ApiService.Modules.Signup.Public;

internal static class SignupResponses
{
    internal static SignupOperationResult<SignupSubmitResponseDto> Refused(SignupOperationStatus status, string type, string? token) =>
        new(status, new SignupSubmitResponseDto(ErrorResult(type), token));
    internal static SignupOperationResult<SignupConfirmResponseDto> ConfirmRefused(SignupOperationStatus status, string type) =>
        new(status, new SignupConfirmResponseDto(ErrorResult(type), null));
    internal static SignupOperationResult<SignupLoadResponseDto> LoadRefused(SignupOperationStatus status, string type) =>
        new(status, new SignupLoadResponseDto(null, [], [], new JsonArray { new JsonObject { ["type"] = type } }));
    private static SignupSubmitResultDto ErrorResult(string type) =>
        new(new JsonObject { ["confirm"] = new JsonArray { new JsonObject { ["type"] = type } } }, [], 0, 0);
}
