namespace Fastasys.ApiService.Data.Entities;

public sealed class EmailTemplateOverride
{
    public required string Key { get; set; }
    public required string Language { get; set; }
    public required string Subject { get; set; }
    public required string Body { get; set; }
    public int Revision { get; set; }
}
