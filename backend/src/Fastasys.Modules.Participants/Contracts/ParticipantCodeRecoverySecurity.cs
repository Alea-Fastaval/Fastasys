using System.Security.Cryptography;
using System.Text;
using Fastasys.ApiService.Contracts;

namespace Fastasys.ApiService.Modules.Participants.Contracts;

public static class ParticipantCodeRecoverySecurity
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);
    public static string TokenHash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    public static string Version(ParticipantProfileData participant) => TokenHash(participant.PasswordHash + "\n" + participant.Email.Trim());
    public static bool Equal(string left, string right) => CryptographicOperations.FixedTimeEquals(
        SHA256.HashData(Encoding.UTF8.GetBytes(left)), SHA256.HashData(Encoding.UTF8.GetBytes(right)));
    public static bool Eligible(ParticipantProfileData participant) => !participant.IsAnnulled && !string.IsNullOrEmpty(participant.PasswordHash);
}
