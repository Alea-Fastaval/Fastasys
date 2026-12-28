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
                options.UseInMemoryDatabase(testDatabaseName);
                return;
            }

            var connectionString = provider.GetRequiredService<IConfiguration>().GetConnectionString("DefaultConnection");
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new InvalidOperationException("ConnectionStrings:DefaultConnection must be configured outside Testing.");
            ConfigurePostgres(options, connectionString, historyTable);
        });

    public static void ConfigurePostgres(DbContextOptionsBuilder options, string connectionString, string historyTable) =>
        options.UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable(historyTable));
}
