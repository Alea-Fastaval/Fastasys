using Fastasys.ApiService.Contracts;
using System.Data.Common;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Signup.Contracts;
using Fastasys.Modules.Signup.Persistence;
using Fastasys.Modules.Signup.Submissions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Tests;

// Actual PostgreSQL fixtures call the owned implementation. The fast synthetic tests
// retain their host-backed in-memory unit of work.
internal sealed class SignupSubmissionTestServices(FastasysDbContext host) : ISignupSubmissionStore
{
    internal static void Register(IServiceCollection services) => services.AddScoped<ISignupSubmissionStore, SignupSubmissionTestServices>();

    private async Task<T> Actual<T>(Func<SignupSubmissionStore, Task<T>> action)
    {
        await using var db = new SignupDbContext(new DbContextOptionsBuilder<SignupDbContext>()
            .UseNpgsql(host.Database.GetConnectionString()).Options);
        return await action(new SignupSubmissionStore(db));
    }

    private async Task Actual(Func<SignupSubmissionStore, Task> action)
    {
        await using var db = new SignupDbContext(new DbContextOptionsBuilder<SignupDbContext>()
            .UseNpgsql(host.Database.GetConnectionString()).Options);
        await action(new SignupSubmissionStore(db));
    }

    public async Task<int> CreateAsync(SignupSubmissionData submission, CancellationToken ct, DbTransaction? transaction = null)
    {
        if (host.Database.IsRelational()) return await Actual(store => store.CreateAsync(submission, ct, transaction));
        var row = new SignupSubmission();
        host.Entry(row).CurrentValues.SetValues(submission);
        host.SignupSubmissions.Add(row);
        await host.SaveChangesAsync(ct);
        return row.Id;
    }

    public async Task<IReadOnlyList<SignupSubmissionData>> ListPendingAsync(CancellationToken ct)
    {
        if (host.Database.IsRelational()) return await Actual(store => store.ListPendingAsync(ct));
        return await host.SignupSubmissions.AsNoTracking().Where(s => s.ConfirmedAt == null)
            .OrderByDescending(s => s.CreatedAt).ThenByDescending(s => s.Id).ToListAsync(ct);
    }

    public async Task<int> DeletePendingAsync(int? id, CancellationToken ct)
    {
        if (host.Database.IsRelational()) return await Actual(store => store.DeletePendingAsync(id, ct));
        var rows = await host.SignupSubmissions.Where(s => s.ConfirmedAt == null && (id == null || s.Id == id)).ToListAsync(ct);
        host.SignupSubmissions.RemoveRange(rows);
        await host.SaveChangesAsync(ct);
        return rows.Count;
    }

    public async Task<SignupSubmissionData?> ReadLockedAsync(string token, DbTransaction? transaction, CancellationToken ct)
    {
        if (host.Database.IsRelational()) return await Actual(store => store.ReadLockedAsync(token, transaction, ct));
        return await host.SignupSubmissions.AsNoTracking().SingleOrDefaultAsync(s => s.Token == token, ct);
    }

    public async Task ConfirmAsync(SignupSubmissionData submission, SignupConfirmationMailIntentData? intent,
        DbTransaction? transaction, CancellationToken ct)
    {
        if (host.Database.IsRelational())
        {
            await Actual(store => store.ConfirmAsync(submission, intent, transaction, ct));
            return;
        }

        var row = await host.SignupSubmissions.SingleAsync(s => s.Id == submission.Id, ct);
        row.ConfirmedAt = submission.ConfirmedAt;
        row.ParticipantId = submission.ParticipantId;
        if (intent is not null)
        {
            var held = new SignupConfirmationMailIntent { TemplateKey = intent.TemplateKey, Language = intent.Language };
            host.Entry(held).CurrentValues.SetValues(intent);
            host.SignupConfirmationMailIntents.Add(held);
        }
        await host.SaveChangesAsync(ct);
    }

    public async Task<int> ClearAsync(DbTransaction? transaction, CancellationToken ct)
    {
        if (host.Database.IsRelational()) return await Actual(store => store.ClearAsync(transaction, ct));
        var rows = await host.SignupSubmissions.ToListAsync(ct);
        host.SignupSubmissions.RemoveRange(rows);
        await host.SaveChangesAsync(ct);
        return rows.Count;
    }
}
