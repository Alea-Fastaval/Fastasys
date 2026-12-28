using System.Security.Cryptography;
using System.Text;

namespace Fastasys.ApiService.Modules.Voting.Domain;

internal static class ScenarioBallotCode
{
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private const int Length = 16;

    public static string Generate()
    {
        var random = RandomNumberGenerator.GetBytes(Length);
        var code = new string(random.Select(value => Alphabet[value & 31]).ToArray());
        return string.Join("-", Enumerable.Range(0, 4).Select(group => code.Substring(group * 4, 4)));
    }

    public static string? Hash(string? input)
    {
        if (input is null || input.Length > 40) return null;
        var code = input.Trim().Replace("-", "", StringComparison.Ordinal).ToUpperInvariant();
        if (code.Length != Length || code.Any(value => !Alphabet.Contains(value))) return null;
        return Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(code)));
    }
}
