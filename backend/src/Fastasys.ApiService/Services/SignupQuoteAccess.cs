using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Fastasys.ApiService.Data.Entities;
using Microsoft.AspNetCore.DataProtection;

namespace Fastasys.ApiService.Services;

// An authenticated load authorizes only read-only quotes. Keep this capability out of submit/confirm, and never
// accept a participant ID or try a six-digit password on the quote endpoint.
public sealed class SignupQuoteAccess(
    IDataProtectionProvider provider,
    TimeProvider clock,
    IHostEnvironment? environment = null
)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);
    private readonly IDataProtector protector = provider.CreateProtector(
        "Fastasys.Signup.Quote.v1",
        environment?.ApplicationName ?? "Test",
        environment?.EnvironmentName ?? "Test"
    );

    public sealed record Ticket(int ParticipantId, string PasswordVersion, DateTimeOffset ExpiresAt, string? AccessSession = null);

    public string? Issue(Participant participant, string? accessSession = null) =>
        participant.PasswordHash is { } hash
            ? protector.Protect(
                JsonSerializer.Serialize(
                    new Ticket(participant.Id, PasswordVersion(hash), clock.GetUtcNow() + Lifetime, accessSession)
                )
            )
            : null;

    public Ticket? Read(string value)
    {
        if (value.Length is 0 or > 4096)
            return null;

        try
        {
            var ticket = JsonSerializer.Deserialize<Ticket>(protector.Unprotect(value));
            return ticket is { ParticipantId: > 0 } && ticket.ExpiresAt > clock.GetUtcNow() ? ticket : null;
        }
        catch (Exception error) when (error is CryptographicException or JsonException or FormatException)
        {
            return null;
        }
    }

    public bool Matches(Ticket ticket, Participant participant) =>
        participant.Id == ticket.ParticipantId
        && participant.PasswordHash is { } hash
        && !ParticipantPasswords.IsLocked(participant, clock.GetUtcNow().UtcDateTime)
        && CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(ticket.PasswordVersion),
            Encoding.UTF8.GetBytes(PasswordVersion(hash))
        );

    private static string PasswordVersion(string passwordHash) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(passwordHash)));
}
