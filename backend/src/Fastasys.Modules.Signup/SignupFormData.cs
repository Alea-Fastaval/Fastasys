using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Signup.Settings;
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

    // Keep the optimistic calendar revision and legacy flag in the owning context.
    public async Task<SignupSettings?> SaveDatesAsync(UpdateSignupDatesDto values, CancellationToken ct)
    {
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
        return settings;
    }
}
