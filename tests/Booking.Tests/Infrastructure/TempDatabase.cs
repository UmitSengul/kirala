using Npgsql;

namespace Booking.Tests.Infrastructure;

/// <summary>
/// AC-14/15 için tek kullanımlık Postgres veritabanı: <c>KIRALA_TEST_DB</c> ile var olan
/// Postgres'e bağlanır, <c>&lt;prefix&gt;_test_&lt;12hex&gt;</c> veritabanı açar ve test bitince
/// <c>DROP DATABASE ... WITH (FORCE)</c> ile siler (Availability/Catalog test deseni).
/// Migration uygulamak çağıranın işidir (her servis kendi DbContext'iyle).
/// </summary>
public sealed class TempDatabase : IAsyncDisposable
{
    private const string AdminDatabase = "postgres";

    private readonly string _adminConnectionString;
    private readonly string _databaseName;

    private TempDatabase(string connectionString, string databaseName, string adminConnectionString)
    {
        ConnectionString = connectionString;
        _databaseName = databaseName;
        _adminConnectionString = adminConnectionString;
    }

    public string ConnectionString { get; }

    public static async Task<TempDatabase> CreateAsync(string prefix, CancellationToken cancellationToken = default)
    {
        var external = Environment.GetEnvironmentVariable("KIRALA_TEST_DB");

        if (string.IsNullOrWhiteSpace(external))
        {
            throw new InvalidOperationException(
                "KIRALA_TEST_DB tanımlı değil. Testler mevcut bir Postgres'e bağlanır; " +
                "örn. Host=10.200.0.2;Port=5432;Database=postgres;Username=kirala;Password=change_me");
        }

        var databaseName = prefix + "_test_" + Guid.NewGuid().ToString("N")[..12];
        var admin = new NpgsqlConnectionStringBuilder(external) { Database = AdminDatabase };

        await using (var connection = new NpgsqlConnection(admin.ConnectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{databaseName}\"", connection);
            await create.ExecuteNonQueryAsync(cancellationToken);
        }

        var target = new NpgsqlConnectionStringBuilder(external) { Database = databaseName };
        return new TempDatabase(target.ConnectionString, databaseName, admin.ConnectionString);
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
}
