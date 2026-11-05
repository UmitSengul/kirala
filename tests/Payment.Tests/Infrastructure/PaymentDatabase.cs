using Npgsql;
using Payment.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Payment.Tests.Infrastructure;

/// <summary>
/// Her test koleksiyonu için taze bir Postgres veritabanı.
/// <para>
/// Sandbox'ta Docker yok: <c>KIRALA_TEST_DB</c> ile var olan bir Postgres'e bağlanılır,
/// <c>payment_test_&lt;12hex&gt;</c> geçici veritabanı oluşturulur, migration uygulanır
/// ve test bitince <c>DROP DATABASE ... WITH (FORCE)</c> ile silinir.
/// </para>
/// </summary>
public sealed class PaymentDatabase : IAsyncDisposable
{
    private const string AdminDatabase = "postgres";

    private readonly string _adminConnectionString;
    private readonly string _databaseName;

    private PaymentDatabase(string connectionString, string databaseName, string adminConnectionString)
    {
        ConnectionString = connectionString;
        _databaseName = databaseName;
        _adminConnectionString = adminConnectionString;
    }

    public string ConnectionString { get; }

    public static async Task<PaymentDatabase> StartAsync(CancellationToken cancellationToken = default)
    {
        var external = Environment.GetEnvironmentVariable("KIRALA_TEST_DB");

        if (string.IsNullOrWhiteSpace(external))
        {
            throw new InvalidOperationException(
                "KIRALA_TEST_DB tanımlı değil. Testler mevcut bir Postgres'e bağlanır; " +
                "örn. Host=10.200.0.2;Port=5432;Database=postgres;Username=kirala;Password=change_me");
        }

        var databaseName = "payment_test_" + Guid.NewGuid().ToString("N")[..12];
        var admin = new NpgsqlConnectionStringBuilder(external) { Database = AdminDatabase };

        await using (var connection = new NpgsqlConnection(admin.ConnectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{databaseName}\"", connection);
            await create.ExecuteNonQueryAsync(cancellationToken);
        }

        var target = new NpgsqlConnectionStringBuilder(external) { Database = databaseName };
        await MigrateAsync(target.ConnectionString, cancellationToken);

        return new PaymentDatabase(target.ConnectionString, databaseName, admin.ConnectionString);
    }

    public PaymentDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<PaymentDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;

        return new PaymentDbContext(options);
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
        var options = new DbContextOptionsBuilder<PaymentDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        await using var db = new PaymentDbContext(options);
        await db.Database.MigrateAsync(cancellationToken);
    }
}
