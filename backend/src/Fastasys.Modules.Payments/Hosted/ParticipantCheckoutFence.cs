using Fastasys.Modules.Payments.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.Modules.Payments.Hosted;

/// <summary>Serializes one participant's provider preparation with manual closure and withdrawal.</summary>
internal static class ParticipantCheckoutFence
{
    // A separate advisory namespace from signup and activity locks; participant ID is the second key.
    private const int Namespace = 1179866199;

    internal static async Task<IAsyncDisposable?> TrySessionAsync(PaymentsDbContext db, int participantId, CancellationToken ct)
    {
        if (!db.Database.IsNpgsql()) return null;
        // Hold only a dedicated, non-pooled session's advisory lock while the external provider runs.
        // Closing this physical connection releases the lock even after cancellation, without holding row locks or a transaction.
        var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(db.Database.GetConnectionString()!) { Pooling = false }.ConnectionString);
        try
        {
            await connection.OpenAsync(ct);
            await using var command = new NpgsqlCommand("SELECT pg_try_advisory_lock(@namespace, @participant)", connection);
            command.Parameters.AddWithValue("namespace", Namespace);
            command.Parameters.AddWithValue("participant", participantId);
            if (await command.ExecuteScalarAsync(ct) is true) return connection;
            await connection.DisposeAsync();
            return null;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    internal static Task<bool> TryTransactionAsync(PaymentsDbContext db, int participantId, CancellationToken ct)
    {
        if (!db.Database.IsNpgsql() || db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("The checkout fence requires an active PostgreSQL transaction.");
        return db.Database.SqlQuery<bool>($"""
            SELECT pg_try_advisory_xact_lock({Namespace}, {participantId}) AS "Value"
            """).SingleAsync(ct);
    }
}
