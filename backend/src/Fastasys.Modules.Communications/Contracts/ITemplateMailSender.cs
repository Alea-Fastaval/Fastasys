namespace Fastasys.ApiService.Modules.Communications.Contracts;

// Immediate delivery only. The caller must not persist sensitive placeholder values.
public interface ITemplateMailSender
{
    bool IsConfigured { get; }
    Task<bool> SendAsync(
        string key, string language, string recipient, IReadOnlyDictionary<string, string> values, CancellationToken ct, bool isTest = false);
}
