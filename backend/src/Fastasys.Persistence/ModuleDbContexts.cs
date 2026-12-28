using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Fastasys.Persistence;

public static class ModuleDbContexts
{
    // One PostgreSQL connection configuration, with an explicit history table owned by each module.
    public static IServiceCollection AddModuleDbContext<TContext>(
        this IServiceCollection services, string historyTable, string testDatabaseName)
        where TContext : DbContext =>
        services.AddDbContext<TContext>((provider, options) =>
        {
            if (provider.GetRequiredService<IHostEnvironment>().IsEnvironment("Testing"))
            {
                var database = provider.GetRequiredService<IConfiguration>()["Testing:DatabaseName"];
                options.UseInMemoryDatabase(database is null ? testDatabaseName : $"{database}_{typeof(TContext).Name}");
                return;
            }

            var connectionString = provider.GetRequiredService<IConfiguration>().GetConnectionString("DefaultConnection");
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new InvalidOperationException("ConnectionStrings:DefaultConnection must be configured outside Testing.");
            ConfigurePostgres(options, connectionString, historyTable);
        }).AddSingleton(new ModuleMigration((provider, ct) =>
            provider.GetRequiredService<TContext>().Database.MigrateAsync(ct)));

    // Registration order is dependency order; the API migrates the legacy context before this list.
    public static async Task MigrateModulesAsync(this IServiceProvider provider, CancellationToken ct = default)
    {
        foreach (var migration in provider.GetServices<ModuleMigration>())
            await migration.Apply(provider, ct);
    }

    private sealed record ModuleMigration(Func<IServiceProvider, CancellationToken, Task> Apply);

    public static async Task<TContext> EnlistPostgresAsync<TContext>(DbTransaction transaction,
        Func<DbContextOptions<TContext>, TContext> create, CancellationToken ct) where TContext : DbContext
    {
        if (transaction.Connection is not { } connection)
            throw new InvalidOperationException("The shared PostgreSQL transaction must be active.");
        var context = create(new DbContextOptionsBuilder<TContext>().UseNpgsql(connection).Options);
        try
        {
            await context.Database.UseTransactionAsync(transaction, ct);
            return context;
        }
        catch
        {
            await context.DisposeAsync();
            throw;
        }
    }

    public static void ConfigurePostgres(DbContextOptionsBuilder options, string connectionString, string historyTable) =>
        options.UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable(historyTable));
}
