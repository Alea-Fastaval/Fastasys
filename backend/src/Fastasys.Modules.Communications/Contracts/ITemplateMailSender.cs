namespace Fastasys.ApiService.Modules.Communications.Contracts;

// Immediate delivery only. The caller must not persist sensitive placeholder values.
public interface ITemplateMailSender
{
    bool IsConfigured { get; }
    // Safe preflight for an edited template. Transport is not invoked.
    Task<bool> CanRenderAsync(string key, string language, IReadOnlyDictionary<string, string> values, CancellationToken ct) => Task.FromResult(true);
    Task<bool> SendAsync(
        string key, string language, string recipient, IReadOnlyDictionary<string, string> values, CancellationToken ct, bool isTest = false);
}
