using Fastasys.ApiService.ReadProjections.Signup;
using Fastasys.Modules.Signup;
using Fastasys.ApiService.Modules.Signup.Confirmation;
using Fastasys.ApiService.Modules.Signup.JuniorWaitlist;
using Fastasys.ApiService.Modules.Signup.Evaluation;
using Fastasys.ApiService.Modules.Signup.Load;
using Fastasys.ApiService.Modules.Signup.Public;
using Fastasys.ApiService.Modules.Signup.Review;
using Fastasys.ApiService.Modules.Signup.Settings;
using Fastasys.ApiService.Workflows.Signup;

namespace Fastasys.ApiService.Modules.Signup;

internal static class SignupModule
{
    internal static IServiceCollection AddSignupModule(this IServiceCollection services) => services
        .AddSignupPersistence()
        .AddScoped<SignupStatusReader>()
        .AddScoped<SignupSettingsOperations>()
        .AddScoped<SignupRegistrationSummary>()
        .AddScoped<SignupConfirmationCapture>()
        .AddScoped<SignupConfirmationProcessor>()
        .AddHostedService<SignupConfirmationWorker>()
        .AddScoped<SignupCodeRecovery>()
        .AddScoped<SignupParticipantAccess>()
        .AddHostedService<SignupCodeRecoveryWorker>()
        .AddScoped<SignupParticipantSnapshot>()
        .AddScoped<SignupIdentity>()
        .AddScoped<SignupEvaluation>()
        .AddSingleton<StaffPreviewMailAttempts>()
        .AddScoped<ReviewSignup>()
        .AddScoped<ConfirmSignup>()
        .AddScoped<JuniorWaitlistOperations>()
        .AddScoped<JuniorWaitlistWithdrawal>()
        .AddScoped<LoadSignup>()
        .AddScoped<ResetSignupYear>();
}
