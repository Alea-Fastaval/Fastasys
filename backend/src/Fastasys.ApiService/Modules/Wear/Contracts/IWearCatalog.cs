namespace Fastasys.ApiService.Modules.Wear.Contracts;

public sealed record WearSignupOptions(IReadOnlyDictionary<int, WearOption> Options, IReadOnlyDictionary<int, WearRules.Attribute> Attributes);

public interface IWearCatalog
{
    Task<IReadOnlyList<SignupWearDto>> ReadPublicTypesAsync(CancellationToken ct);
    Task<WearSignupImage?> ReadPublicImageAsync(int id, CancellationToken ct);
    Task<WearSignupOptions> ReadOptionsAsync(CancellationToken ct);
}
