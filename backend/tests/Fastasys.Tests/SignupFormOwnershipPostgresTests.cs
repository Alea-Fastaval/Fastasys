using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Signup.Settings;
using Fastasys.Modules.Signup;
using Fastasys.Modules.Signup.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Tests;

public sealed class SignupFormOwnershipPostgresTests
{
    [PostgresFact]
    public async Task OwnerPersistsDatesAndRejectsAnOlderEditorWhileHostReadsTheSameRow()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(ct);
        await using var first = new SignupDbContext(database.SignupOptions);
        await using var second = new SignupDbContext(database.SignupOptions);
        await using var host = new FastasysDbContext(database.Options);
        var firstStore = new SignupFormData(first);
        var secondStore = new SignupFormData(second);
        Assert.Equal(0, (await secondStore.ReadSettingsAsync(ct))!.DatesRevision);
        var opening = new DateTime(2027, 1, 15, 10, 0, 0);
        var edit = new UpdateSignupDatesDto
        {
            Revision = 0,
            SignupStartLocal = opening,
            SignupEnd = new DateOnly(2027, 3, 10),
            JuniorSignupStartLocal = null,
            ConventionStart = new DateOnly(2027, 3, 24),
            ConventionEnd = new DateOnly(2027, 3, 29),
            PayByDay = new DateOnly(2027, 3, 15),
        };

        Assert.NotNull(await firstStore.SaveDatesAsync(edit, ct));
        Assert.Null(await secondStore.SaveDatesAsync(edit with { SignupStartLocal = opening.AddDays(1) }, ct));
        var stored = await host.SignupSettings.AsNoTracking().SingleAsync(ct);
        Assert.Equal((opening, 1), (stored.SignupStartLocal, stored.DatesRevision));
        Assert.Equal(0, await host.SignupFormPages.CountAsync(ct));
        Assert.Empty(await host.SignupConfigModules.ToListAsync(ct));
    }
}
