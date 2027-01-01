using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Signup.Settings;
using Fastasys.ApiService.Modules.Signup.Forms;
using Npgsql;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Fastasys.Modules.Signup;

public sealed class SignupFormData
{
    private readonly DbContext db;
    internal SignupFormData(DbContext db) => this.db = db;
    internal DbSet<SignupFormPage> SignupFormPages => db.Set<SignupFormPage>();
    internal DbSet<SignupConfigModule> SignupConfigModules => db.Set<SignupConfigModule>();
    internal DatabaseFacade Database => db.Database;
    internal ChangeTracker ChangeTracker => db.ChangeTracker;
    internal int SaveChanges() => db.SaveChanges();
    internal Task<int> SaveChangesAsync(CancellationToken ct) => db.SaveChangesAsync(ct);

    public Task<SignupSettings?> ReadSettingsAsync(CancellationToken ct) =>
        db.Set<SignupSettings>().AsNoTracking().SingleOrDefaultAsync(s => s.Id == SignupSettings.SingletonId, ct);

    public async Task<SignupPublicRelease> ReadPublicReleaseAsync(CancellationToken ct)
    {
        var release = await SignupConfigModules.AsNoTracking().SingleOrDefaultAsync(m => m.Key == SignupPublicRelease.Key, ct);
        return SignupPublicRelease.Read(release?.Revision ?? 0, release?.Definition);
    }

    public async Task<bool> SavePublicReleaseAsync(SignupPublicRelease release, CancellationToken ct)
    {
        await using var transaction = db.Database.IsNpgsql() ? await db.Database.BeginTransactionAsync(ct) : null;
        await SignupReleaseLock.ExclusiveAsync(db, ct);
        // Calendar validation happened at the API boundary; recheck the revision under the same lock as the write.
        if (((await ReadSettingsAsync(ct))?.DatesRevision ?? 0) != release.DatesRevision) return false;
        var module = await SignupConfigModules.SingleOrDefaultAsync(m => m.Key == SignupPublicRelease.Key, ct);
        if ((module?.Revision ?? 0) != release.Revision) return false;
        if (module is null)
        {
            module = new SignupConfigModule { Key = SignupPublicRelease.Key };
            SignupConfigModules.Add(module);
        }
        module.Definition = release.Definition();
        module.Revision++;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return false; }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return false;
        }
        if (transaction is not null) await transaction.CommitAsync(ct);
        return true;
    }

    // Keep the optimistic calendar revision and legacy flag in the owning context.
    public async Task<SignupSettings?> SaveDatesAsync(UpdateSignupDatesDto values, CancellationToken ct)
    {
        await using var transaction = db.Database.IsNpgsql() ? await db.Database.BeginTransactionAsync(ct) : null;
        await SignupReleaseLock.ExclusiveAsync(db, ct);
        var settings = await db.Set<SignupSettings>().SingleOrDefaultAsync(s => s.Id == SignupSettings.SingletonId, ct);
        if ((settings?.DatesRevision ?? 0) != values.Revision) return null;
        if (settings is null)
        {
            settings = new SignupSettings();
            db.Set<SignupSettings>().Add(settings);
        }
        settings.SignupStartLocal = values.SignupStartLocal;
        settings.SignupStart = values.SignupStartLocal is { } opening ? DateOnly.FromDateTime(opening) : null;
        // An intentional schedule edit supersedes the legacy switch, including clearing the opening time.
        settings.IsOpen = false;
        settings.SignupEnd = values.SignupEnd;
        settings.JuniorSignupStart = values.JuniorSignupStartLocal;
        settings.ConventionStart = values.ConventionStart;
        settings.ConventionEnd = values.ConventionEnd;
        settings.PayByDay = values.PayByDay;
        settings.DatesRevision++;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return null; }
        if (transaction is not null) await transaction.CommitAsync(ct);
        return settings;
    }
}
