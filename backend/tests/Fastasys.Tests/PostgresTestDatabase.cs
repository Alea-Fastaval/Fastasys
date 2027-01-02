using Fastasys.Modules.Signup.Persistence;
using Fastasys.Modules.Activities.Persistence;
using Fastasys.Modules.Payments.Persistence;
using Fastasys.Modules.Participants.Persistence;
using Fastasys.Modules.HeroForce.Persistence;
using Fastasys.Modules.Lodging.Persistence;
using Fastasys.Modules.Rooms.Persistence;
using Fastasys.Modules.Wear.Persistence;
using Fastasys.Modules.Food.Persistence;
using Fastasys.Modules.Tickets.Persistence;
using Fastasys.Modules.Finance.Persistence;
using Fastasys.Modules.OrganizerAreas.Persistence;
using Fastasys.Modules.Voting.Persistence;
using Fastasys.Modules.Outlets.Persistence;
using Fastasys.ApiService.Modules;
using Fastasys.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Fastasys.Modules.Communications.Persistence;
using Fastasys.Modules.Boardgames.Persistence;
using System.Runtime.CompilerServices;
using Fastasys.ApiService.Data;
using Fastasys.Modules.AnnualCalendar.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

[assembly: AssemblyFixture(typeof(Fastasys.Tests.PostgresTemplateFixture))]

namespace Fastasys.Tests;

public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = 0)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("FASTASYS_TEST_POSTGRES")))
            Skip = "Set FASTASYS_TEST_POSTGRES to run PostgreSQL migration, constraint, and concurrency tests";
    }
}

public sealed class PostgresTheoryAttribute : TheoryAttribute
{
    public PostgresTheoryAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = 0)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("FASTASYS_TEST_POSTGRES")))
            Skip = "Set FASTASYS_TEST_POSTGRES to run PostgreSQL integration tests";
    }
}

/// <summary>Creates and drops only a generated database, never the database in FASTASYS_TEST_POSTGRES.</summary>
internal sealed class PostgresTestDatabase(string connectionString, string name) : IAsyncDisposable
{
    // Tests targeting the schema before user welcome mail must not use the current User model to insert.
    internal static async Task<int> InsertLegacyUserAsync(
        FastasysDbContext db, Fastasys.ApiService.Data.Entities.User user, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO users ("Username", "PasswordHash", "Email", "FirstName", "LastName", "IsActive", "CreatedAt")
            VALUES ({user.Username}, {user.PasswordHash}, {user.Email}, {user.FirstName}, {user.LastName}, {user.IsActive}, {user.CreatedAt})
            """, ct);
        return await db.Database.SqlQuery<int>($"SELECT \"Id\" AS \"Value\" FROM users WHERE \"Username\" = {user.Username}")
            .SingleAsync(ct);
    }

    // Historical ownership tests deliberately migrate to a schema prior to AddActivityMaximumAge.
    // Seed only the columns present at that point; the current EF Activity model is not valid until the activities module migrates.
    internal static async Task<int> InsertLegacyActivityAsync(FastasysDbContext db, string title, CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO activities ("Title", "TitleEnglish", "Author", "Type", "DescriptionDanish", "DescriptionEnglish",
                    "ContentWarningsDanish", "ContentWarningsEnglish", "TeaserDanish", "TeaserEnglish", "Note",
                    "DurationHours", "MinPlayersPerTeam", "MaxPlayersPerTeam", "GameMastersPerTeam", "Price", "MaxSignups",
                    "MinAge", "CanSignUp", "IsHidden", "IsRoomExclusive", "IsTimeExclusive", "IsReplayable",
                    "PlayerLanguage", "GameMasterLanguage", "KarmaType", "AutoSignupCategory", "WordPressId", "UpdatedAt")
                VALUES ({title}, '', '', 'BoardGame', '', '', '', '', '', '', '', 0, 0, 0, 0, 0, 0,
                    NULL, TRUE, FALSE, TRUE, TRUE, FALSE, 'Danish', 'Danish', 0, 'None', 0, now())
                """, ct);
            return await db.Database.SqlQueryRaw<int>(
                """SELECT currval(pg_get_serial_sequence('activities', 'Id'))::int AS "Value" """).SingleAsync(ct);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    internal string ConnectionString => new NpgsqlConnectionStringBuilder(connectionString) { Database = name, Pooling = false }.ConnectionString;

    public DbContextOptions<FastasysDbContext> Options => new DbContextOptionsBuilder<FastasysDbContext>()
        .UseNpgsql(ConnectionString).Options;

    internal DbContextOptions<AnnualCalendarDbContext> CalendarOptions => ModuleOptions<AnnualCalendarDbContext>(AnnualCalendarDbContext.HistoryTable);
    internal DbContextOptions<BoardgamesDbContext> BoardgamesOptions => ModuleOptions<BoardgamesDbContext>(BoardgamesDbContext.HistoryTable);
    internal DbContextOptions<CommunicationsDbContext> CommunicationsOptions => ModuleOptions<CommunicationsDbContext>(CommunicationsDbContext.HistoryTable);

    internal DbContextOptions<OutletsDbContext> OutletsOptions => ModuleOptions<OutletsDbContext>(OutletsDbContext.HistoryTable);

    internal DbContextOptions<VotingDbContext> VotingOptions => ModuleOptions<VotingDbContext>(VotingDbContext.HistoryTable);

    internal DbContextOptions<OrganizerAreasDbContext> OrganizerAreasOptions => ModuleOptions<OrganizerAreasDbContext>(OrganizerAreasDbContext.HistoryTable);

    internal DbContextOptions<FinanceDbContext> FinanceOptions => ModuleOptions<FinanceDbContext>(FinanceDbContext.HistoryTable);

    internal DbContextOptions<TicketsDbContext> TicketsOptions => ModuleOptions<TicketsDbContext>(TicketsDbContext.HistoryTable);

    internal DbContextOptions<FoodDbContext> FoodOptions => ModuleOptions<FoodDbContext>(FoodDbContext.HistoryTable);

    internal DbContextOptions<WearDbContext> WearOptions => ModuleOptions<WearDbContext>(WearDbContext.HistoryTable);

    internal DbContextOptions<RoomsDbContext> RoomsOptions => ModuleOptions<RoomsDbContext>(RoomsDbContext.HistoryTable);

    internal DbContextOptions<LodgingDbContext> LodgingOptions => ModuleOptions<LodgingDbContext>(LodgingDbContext.HistoryTable);

    internal DbContextOptions<HeroDbContext> HeroOptions => ModuleOptions<HeroDbContext>(HeroDbContext.HistoryTable);

    internal DbContextOptions<ActivitiesDbContext> ActivitiesOptions => ModuleOptions<ActivitiesDbContext>(ActivitiesDbContext.HistoryTable);
    internal DbContextOptions<PaymentsDbContext> PaymentsOptions => ModuleOptions<PaymentsDbContext>(PaymentsDbContext.HistoryTable);
    internal DbContextOptions<SignupDbContext> SignupOptions => ModuleOptions<SignupDbContext>(SignupDbContext.HistoryTable);
    internal DbContextOptions<ParticipantsDbContext> ParticipantsOptions => ModuleOptions<ParticipantsDbContext>(ParticipantsDbContext.HistoryTable);

    private DbContextOptions<T> ModuleOptions<T>(string historyTable) where T : DbContext
    {
        var options = new DbContextOptionsBuilder<T>();
        ModuleDbContexts.ConfigurePostgres(options, ConnectionString, historyTable);
        return options.Options;
    }

    internal string Name => name;

    // Historical migrations and schema upgrade/rollback scenarios intentionally start from an empty database.
    public static Task<PostgresTestDatabase> CreateAsync(CancellationToken ct) => CreateAsync(ct, null);

    // Every ordinary integration case still owns a separate database, cloned from a migration-only schema.
    public static async Task<PostgresTestDatabase> CreateMigratedAsync(CancellationToken ct)
    {
        var template = await PostgresTemplateFixture.TemplateAsync.WaitAsync(ct);
        return await CreateAsync(ct, template.Name);
    }

    private static async Task<PostgresTestDatabase> CreateAsync(CancellationToken ct, string? template)
    {
        var connectionString = Environment.GetEnvironmentVariable("FASTASYS_TEST_POSTGRES")!;
        var name = $"fastasys_test_{Guid.NewGuid():N}";
        var database = new PostgresTestDatabase(connectionString, name);
        try
        {
            await using var admin = new NpgsqlConnection(connectionString);
            await admin.OpenAsync(ct);
            // Both names are generated by this fixture and never come from the connection string or test data.
            var sql = template is null ? $"CREATE DATABASE {name}" : $"CREATE DATABASE {name} TEMPLATE {template}";
            await using var create = new NpgsqlCommand(sql, admin);
            await create.ExecuteNonQueryAsync(ct);
            return database;
        }
        catch
        {
            // Cancellation can arrive after PostgreSQL has completed CREATE DATABASE.
            await database.DisposeAsync();
            throw;
        }
    }

    internal async Task PreventConnectionsAsync()
    {
        await using var admin = new NpgsqlConnection(connectionString);
        await admin.OpenAsync(CancellationToken.None);
        await using var command = new NpgsqlCommand($"ALTER DATABASE {name} ALLOW_CONNECTIONS false", admin);
        await command.ExecuteNonQueryAsync(CancellationToken.None);
    }

    public async ValueTask DisposeAsync()
    {
        await using var admin = new NpgsqlConnection(connectionString);
        await admin.OpenAsync(CancellationToken.None);
        // The identifier is generated in CreateAsync, never taken from user input.
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS {name} WITH (FORCE)", admin);
        await drop.ExecuteNonQueryAsync(CancellationToken.None);
    }
}

// xUnit disposes this assembly fixture after all cases (including concurrent cases) have finished.
// The lazy task is shared once per process; no connections survive template migration.
public sealed class PostgresTemplateFixture : IAsyncDisposable
{
    private static readonly Lazy<Task<PostgresTestDatabase>> Template = new(CreateTemplateAsync);

    internal static Task<PostgresTestDatabase> TemplateAsync => Template.Value;

    private static async Task<PostgresTestDatabase> CreateTemplateAsync()
    {
        // Do not bind the process-owned initialization to one test's cancellation token.
        var database = await PostgresTestDatabase.CreateAsync(CancellationToken.None);
        try
        {
            // Run the same ordered migration path as deployment; no HTTP host or seed is started.
            var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
            {
                DisableDefaults = true,
                EnvironmentName = Environments.Production,
            });
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = database.ConnectionString,
            });
            builder.Services.AddDbContext<FastasysDbContext>(options => options.UseNpgsql(database.ConnectionString));
            builder.Services.AddFastasysModules();
            using (var host = builder.Build())
            {
                await using var scope = host.Services.CreateAsyncScope();
                await scope.ServiceProvider.MigrateDatabaseAsync(CancellationToken.None);
            }
            await database.PreventConnectionsAsync();
            return database;
        }
        catch
        {
            await database.DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (!Template.IsValueCreated) return;

        PostgresTestDatabase template;
        try
        {
            template = await Template.Value;
        }
        catch
        {
            // Initialization failed in a test and already attempted its own cleanup.
            // Do not report the same exception a second time during assembly teardown.
            return;
        }
        await template.DisposeAsync();
    }
}
