namespace Fastasys.Modules.Communications.Persistence;

internal sealed class EmailTemplateOverride
{
    public required string Key { get; set; }
    public required string Language { get; set; }
    public required string Subject { get; set; }
    public required string Body { get; set; }
    public int Revision { get; set; }
}
