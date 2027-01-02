using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Services;
using Fastasys.ApiService.Workflows.Signup;

namespace Fastasys.ApiService.Modules.Signup.Public;

public sealed record SignupIdentityResult(string? Refusal, SignupOperationStatus Status, int? ParticipantId)
{
    public string? CredentialVersion { get; init; }
}

public sealed class SignupIdentity(IParticipantSignupWrites participantWrites, SignupPasswordGuard passwordGuard, ILogger<SignupController> logger, SignupParticipantAccess? access = null)
{
    public async Task<SignupIdentityResult> CheckPasswordAsync(SignupInfoDto info, DateTime now, string address, CancellationToken ct)
    {
        if (info.AccessSession is not null)
        {
            if (info.Password is not null || info.Id is null || access is null
                || await access.ValidateAsync(info.AccessSession, info.Id, null, ct) is not { } session)
                return new("wrong_info", SignupOperationStatus.Invalid, null);
            return new(null, SignupOperationStatus.Success, session.ParticipantId) { CredentialVersion = session.CredentialVersion };
        }
        if (passwordGuard.IsBlocked(address))
            return new("too_many_attempts", SignupOperationStatus.Throttled, null);
        var found = await participantWrites.VerifyIdAsync(info.Id, info.Password, now, ct);
        if (found.ParticipantId.HasValue)
            return new(null, SignupOperationStatus.Success, found.ParticipantId) { CredentialVersion = found.CredentialVersion };
        if (found.Outcome == ParticipantSignupAuthentication.Locked)
            return new("password_locked", SignupOperationStatus.Invalid, null);
        passwordGuard.CountWrong(address);
        logger.LogInformation("Wrong signup password for participant {ParticipantId}", info.Id);
        return new("wrong_info", SignupOperationStatus.Invalid, null);
    }

    public async Task<SignupIdentityResult> CheckLoadPasswordAsync(string id, string password, DateTime now, string address, CancellationToken ct)
    {
        if (passwordGuard.IsBlocked(address))
            return new("too_many_attempts", SignupOperationStatus.Throttled, null);
        var found = await participantWrites.VerifyIdentifierAsync(id, password, now, ct);
        if (found.ParticipantId.HasValue)
            return new(null, SignupOperationStatus.Success, found.ParticipantId) { CredentialVersion = found.CredentialVersion };
        if (found.Outcome == ParticipantSignupAuthentication.Locked)
            return new("password_locked", SignupOperationStatus.Invalid, null);
        passwordGuard.CountWrong(address);
        return new("wrong_info", SignupOperationStatus.Invalid, null);
    }
}
