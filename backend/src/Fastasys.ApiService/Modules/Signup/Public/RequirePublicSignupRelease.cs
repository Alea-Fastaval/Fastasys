using Fastasys.ApiService.Modules.Signup.Settings;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Fastasys.ApiService.Modules.Signup.Public;

/// <summary>Protect the public HTTP boundary independently of the visible route. Staff preview never uses these actions.</summary>
public sealed class RequirePublicSignupRelease(SignupStatusReader reader) : IAsyncActionFilter
{
    private static readonly object AuthorizedRequest = new();

    // Direct isolated service tests have no action-filter execution; real HTTP calls always recheck this authorization.
    internal static bool RequiresRecheck(HttpContext? context) =>
        context?.GetEndpoint() is not null || context?.Items.ContainsKey(AuthorizedRequest) == true;

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var status = await reader.ReadAsync(context.HttpContext.RequestAborted);
        var load = context.ActionArguments.Values.Any(value => value is SignupLoadRequestDto);
        if (status.PublicSignupReleased && (!load || status.IsSignupOpen || status.IsSignupFinished))
        {
            context.HttpContext.Items[AuthorizedRequest] = true;
            await next();
            return;
        }

        // Preserve the usual closed-signup response so an interrupted browser does not mistake rejection for unknown confirmation.
        var request = context.ActionArguments.Values.FirstOrDefault(value => value is SignupQuoteRequestDto or SignupSubmitRequestDto
            or SignupConfirmRequestDto or SignupLoadRequestDto);
        object? body = request switch
        {
            SignupQuoteRequestDto => new SignupQuoteDto(null, null, "signup_closed"),
            SignupSubmitRequestDto => SignupResponses.Refused(SignupOperationStatus.Forbidden, "signup_closed", token: null).Value,
            SignupConfirmRequestDto => SignupResponses.ConfirmRefused(SignupOperationStatus.Forbidden, "signup_closed").Value,
            SignupLoadRequestDto => SignupResponses.LoadRefused(SignupOperationStatus.Forbidden, "signup_closed").Value,
            _ => null,
        };
        context.Result = new ObjectResult(body) { StatusCode = StatusCodes.Status403Forbidden };
    }
}
