namespace Fastasys.ApiService.Modules.Communications.Contracts;

public interface IEmailTemplateAvailability
{
    bool Supports(string templateKey, string language);
}
