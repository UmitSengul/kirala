using Microsoft.EntityFrameworkCore;
using Npgsql;
using Settlement.Api.Data;

namespace Settlement.Tests.Infrastructure;

/// <summary>
/// Her test sınıfı için taze bir Postgres veritabanı. <c>KIRALA_TEST_DB</c> zorunludur: paylaşımlı
/// test Postgres'inde geçici DB oluşturulur, migration uygulanır ve test bitince silinir. Docker
/// yoksa sessiz skip yoktur (Search broker testiyle aynı ilke).
/// </summary>
public sealed class SettlementDatabase : IAsyncDisposable
{
    private const string AdminDatabase = "postgres";

    private readonly string _adminConnectionString;
    private readonly string _databaseName;

    private SettlementDatabase(string connectionString, string databaseName, string adminConnectionString)
    {
        ConnectionString = connectionString;
        _databaseName = databaseName;
        _adminConnectionString = adminConnectionString;
    }

    public string ConnectionString { get; }

    public static async Task<SettlementDatabase> StartAsync(CancellationToken cancellationToken = default)
    {
        var external = Environment.GetEnvironmentVariable("KIRALA_TEST_DB");

        if (string.IsNullOrWhiteSpace(external))
        {
            throw new InvalidOperationException(
                "KIRALA_TEST_DB tanımlı değil; Settlement testleri gerçek Postgres ister " +
                "(örn. Host=10.200.0.2;Port=5432;Database=postgres;Username=kirala;Password=change_me). " +
                "Sessiz skip yasak.");
        }

        var databaseName = "settlement_test_" + Guid.NewGuid().ToString("N")[..12];
        var admin = new NpgsqlConnectionStringBuilder(external) { Database = AdminDatabase };

        await using (var connection = new NpgsqlConnection(admin.ConnectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{databaseName}\"", connection);
            await create.ExecuteNonQueryAsync(cancellationToken);
        }

        var target = new NpgsqlConnectionStringBuilder(external) { Database = databaseName };
        await MigrateAsync(target.ConnectionString, cancellationToken);

        return new SettlementDatabase(target.ConnectionString, databaseName, admin.ConnectionString);
    }

    public SettlementDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<SettlementDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;

        return new SettlementDbContext(options);
    }

    public async ValueTask DisposeAsync()
    {
        await using var connection = new NpgsqlConnection(_adminConnectionString);
        await connection.OpenAsync();
        await using var drop = new NpgsqlCommand(
            $"DROP DATABASE IF EXISTS \"{_databaseName}\" WITH (FORCE)",
            connection);
        await drop.ExecuteNonQueryAsync();
    }

    private static async Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        var options = new DbContextOptionsBuilder<SettlementDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        await using var db = new SettlementDbContext(options);
        await db.Database.MigrateAsync(cancellationToken);
    }
}
