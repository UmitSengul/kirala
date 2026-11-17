using Availability.Api.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Availability.Tests.Infrastructure;

/// <summary>
/// Her test koleksiyonu için taze bir Postgres veritabanı.
/// <para>
/// Sandbox'ta Docker yok: <c>KIRALA_TEST_DB</c> ile var olan bir Postgres'e bağlanılır,
/// <c>availability_test_&lt;12hex&gt;</c> geçici veritabanı oluşturulur, migration uygulanır
/// ve test bitince <c>DROP DATABASE ... WITH (FORCE)</c> ile silinir.
/// </para>
/// </summary>
public sealed class AvailabilityDatabase : IAsyncDisposable
{
    private const string AdminDatabase = "postgres";

    /// <summary>
    /// Test-only komut zaman aşımı. <c>AC_4_50_paralel_istek_tek_kazanan</c> 50 eşzamanlı INSERT'i
    /// aynı item/period için dener; Postgres <c>EXCLUDE</c> kısıtı bu satırları serileştirir ve yüklü
    /// anda son istekler Npgsql'in varsayılan 30 sn <c>CommandTimeout</c>'una takılıp
    /// <c>NpgsqlException</c> üretiyordu (test artefaktı, üretim hatası değil). 120 sn, serileşmenin
    /// tamamlanmasına yeter; iddia (tek kazanan) değişmez.
    /// </summary>
    private const int TestCommandTimeoutSeconds = 120;

    private readonly string _adminConnectionString;
    private readonly string _databaseName;

    private AvailabilityDatabase(string connectionString, string databaseName, string adminConnectionString)
    {
        ConnectionString = connectionString;
        _databaseName = databaseName;
        _adminConnectionString = adminConnectionString;
    }

    public string ConnectionString { get; }

    public static async Task<AvailabilityDatabase> StartAsync(CancellationToken cancellationToken = default)
    {
        var external = Environment.GetEnvironmentVariable("KIRALA_TEST_DB");

        if (string.IsNullOrWhiteSpace(external))
        {
            throw new InvalidOperationException(
                "KIRALA_TEST_DB tanımlı değil. Testler mevcut bir Postgres'e bağlanır; " +
                "örn. Host=10.200.0.2;Port=5432;Database=postgres;Username=kirala;Password=change_me");
        }

        var databaseName = "availability_test_" + Guid.NewGuid().ToString("N")[..12];
        var admin = new NpgsqlConnectionStringBuilder(external)
        {
            Database = AdminDatabase,
            CommandTimeout = TestCommandTimeoutSeconds,
        };

        await using (var connection = new NpgsqlConnection(admin.ConnectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{databaseName}\"", connection);
            await create.ExecuteNonQueryAsync(cancellationToken);
        }

        var target = new NpgsqlConnectionStringBuilder(external)
        {
            Database = databaseName,
            CommandTimeout = TestCommandTimeoutSeconds,
        };
        await MigrateAsync(target.ConnectionString, cancellationToken);

        return new AvailabilityDatabase(target.ConnectionString, databaseName, admin.ConnectionString);
    }

    public AvailabilityDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<AvailabilityDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;

        return new AvailabilityDbContext(options);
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
        var options = new DbContextOptionsBuilder<AvailabilityDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        await using var db = new AvailabilityDbContext(options);
        await db.Database.MigrateAsync(cancellationToken);
    }
}
