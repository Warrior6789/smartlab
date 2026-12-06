using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartLab.DAL.Context;

namespace SmartLab.Tests.Integration.Infrastructure;

/// <summary>
/// Builds the throw-away test database inside the Docker container: tables from AppDbContext (the scaffolded copy of
/// smartlab_db), then the CHECK constraints and reference rows. Never used for the real database: no migrations.
/// </summary>
public static class TestDatabase
{
    public static async Task CreateAsync(string connectionString)
    {
        EnsureLocal(connectionString);

        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options;
        await using var context = new AppDbContext(options);
        await context.Database.EnsureCreatedAsync();

        foreach (var file in new[] { "check-constraints.sql", "reference-data.sql" })
        {
            var sql = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Integration", "Database", file));
            await context.Database.ExecuteSqlRawAsync(sql);
        }
    }

    /// <summary>Refuses anything but a database on this machine, so a test can never touch Neon.</summary>
    public static void EnsureLocal(string connectionString)
    {
        var host = new NpgsqlConnectionStringBuilder(connectionString).Host;
        if (host != "localhost" && host != "127.0.0.1")
            throw new InvalidOperationException($"Integration tests only run against a local container, not '{host}'.");
    }
}
