using Catalog.Api.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Catalog.Tests.Infrastructure;

/// <summary>
/// Her test sınıfı için taze bir Postgres veritabanı.
/// <para>
/// Varsayılan: Testcontainers (Docker). Docker yoksa <c>KIRALA_TEST_DB</c> ortam değişkeniyle
/// var olan bir Postgres'e bağlanılır; geçici veritabanı oluşturulur ve test bitince silinir.
/// </para>
/// </summary>
public sealed class CatalogDatabase : IAsyncDisposable
{
    private const string AdminDatabase = "postgres";

    private readonly PostgreSqlContainer? _container;
    private readonly string? _adminConnectionString;
    private readonly string _databaseName;

    private CatalogDatabase(
        string connectionString,
        string databaseName,
        string? adminConnectionString,
        PostgreSqlContainer? container)
    {
        ConnectionString = connectionString;
        _databaseName = databaseName;
        _adminConnectionString = adminConnectionString;
        _container = container;
    }

    public string ConnectionString { get; }

    public static async Task<CatalogDatabase> StartAsync(CancellationToken cancellationToken = default)
    {
        var external = Environment.GetEnvironmentVariable("KIRALA_TEST_DB");

        if (!string.IsNullOrWhiteSpace(external))
        {
            var databaseName = "catalog_test_" + Guid.NewGuid().ToString("N")[..12];
            var admin = new NpgsqlConnectionStringBuilder(external) { Database = AdminDatabase };

            await using (var connection = new NpgsqlConnection(admin.ConnectionString))
            {
                await connection.OpenAsync(cancellationToken);
                await using var create = new NpgsqlCommand($"CREATE DATABASE \"{databaseName}\"", connection);
                await create.ExecuteNonQueryAsync(cancellationToken);
            }

            var target = new NpgsqlConnectionStringBuilder(external) { Database = databaseName };
            await MigrateAsync(target.ConnectionString, cancellationToken);

            return new CatalogDatabase(target.ConnectionString, databaseName, admin.ConnectionString, null);
        }

        const string containerDatabase = "kirala_test";

        var container = new PostgreSqlBuilder("postgres:17")
            .WithDatabase(containerDatabase)
            .Build();
        await container.StartAsync(cancellationToken);

        var containerConnectionString = container.GetConnectionString();
        await MigrateAsync(containerConnectionString, cancellationToken);

        return new CatalogDatabase(containerConnectionString, containerDatabase, null, container);
    }

    public CatalogDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<CatalogDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;

        return new CatalogDbContext(options);
    }

    public async ValueTask DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
            return;
        }

        await using var connection = new NpgsqlConnection(_adminConnectionString);
        await connection.OpenAsync();
        await using var drop = new NpgsqlCommand(
            $"DROP DATABASE IF EXISTS \"{_databaseName}\" WITH (FORCE)",
            connection);
        await drop.ExecuteNonQueryAsync();
    }

    private static async Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        var options = new DbContextOptionsBuilder<CatalogDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        await using var db = new CatalogDbContext(options);
        await db.Database.MigrateAsync(cancellationToken);
    }
}
