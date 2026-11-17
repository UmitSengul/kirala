using System.Text.Json;
using Kirala.Messaging.Consumer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MongoDB.Bson;
using MongoDB.Driver;
using Npgsql;
using Settlement.Api.Data;

namespace Kirala.Host.Tests;

/// <summary>
/// K4: iki tüketici (Search + Settlement) aynı host'ta, birbirinin observer'ına/handler'ına
/// karışmadan çalışmalı. Test hem kompozisyonu (iki <see cref="RabbitMqConsumerHost"/> + keyed
/// kayıtlar) hem **iş sonucunu** doğrular:
/// <list type="bullet">
/// <item><c>item.upserted</c> → Search indeksi (Mongo <c>items</c>)</item>
/// <item><c>booking.confirmed</c> → Settlement defteri (<c>ledger_entries</c>)</item>
/// </list>
/// Not: Search yalnız <c>item.*</c>, Settlement yalnız <c>booking.confirmed</c>/<c>payment.refunded</c>
/// anahtarlarına bağlıdır; tek bir olay iki tüketiciye birden gitmez (routing sözleşmesi).
/// Bu test iki tüketicinin de gerçek işleyicilerle çalıştığını tek host'ta kanıtlar.
/// </summary>
public sealed class ConsumerMultiModuleTests : IAsyncLifetime
{
    private const string SearchKey = "search";
    private const string SettlementKey = "settlement";

    private readonly string _mongoConnectionString =
        Environment.GetEnvironmentVariable("KIRALA_TEST_MONGO")
        ?? throw new InvalidOperationException(
            "KIRALA_TEST_MONGO tanımlı değil. İki tüketici testi gerçek Mongo ister (sessiz skip yasak).");

    private readonly string _mongoDatabaseName = "kirala_host_test_" + Guid.NewGuid().ToString("N")[..12];

    private TempDatabase _settlementDatabase = null!;

    public async Task InitializeAsync()
    {
        _settlementDatabase = await TempDatabase.CreateAsync("settlement");

        var options = new DbContextOptionsBuilder<SettlementDbContext>()
            .UseNpgsql(_settlementDatabase.ConnectionString)
            .Options;

        await using var db = new SettlementDbContext(options);
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        var client = new MongoClient(_mongoConnectionString);
        await client.DropDatabaseAsync(_mongoDatabaseName);

        await _settlementDatabase.DisposeAsync();
    }

    [Fact]
    public async Task K4_iki_tuketici_ayni_hostta_is_uretir()
    {
        using var factory = new ConsumerFactory(
            _mongoConnectionString,
            _mongoDatabaseName,
            _settlementDatabase.ConnectionString);
        using var client = factory.CreateClient();

        // 1) Kompozisyon: iki tüketici de kayıtlı (keyed handler/observer ayrı).
        var consumers = factory.Services.GetServices<IHostedService>()
            .OfType<RabbitMqConsumerHost>()
            .ToArray();

        Assert.Equal(2, consumers.Length);

        var searchHandler = factory.Services.GetRequiredKeyedService<IConsumerHandler>(SearchKey);
        var settlementHandler = factory.Services.GetRequiredKeyedService<IConsumerHandler>(SettlementKey);
        Assert.NotSame(searchHandler, settlementHandler);

        // 2) İş: item.upserted → Search indeksi.
        var itemId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        var searchResult = await searchHandler.HandleAsync(
            ItemUpsertedBody(itemId, now),
            CancellationToken.None);

        Assert.Equal(ConsumerHandlingResult.Processed, searchResult);

        var mongo = new MongoClient(_mongoConnectionString);
        var indexed = await WaitForAsync(
            () => mongo.GetDatabase(_mongoDatabaseName)
                .GetCollection<BsonDocument>("items")
                .CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty),
            expected: 1);

        Assert.Equal(1, indexed);

        // 3) İş: booking.confirmed → Settlement defteri.
        var bookingId = Guid.NewGuid();
        var settlementResult = await settlementHandler.HandleAsync(
            BookingConfirmedBody(bookingId, now),
            CancellationToken.None);

        Assert.Equal(ConsumerHandlingResult.Processed, settlementResult);

        await using var connection = new NpgsqlConnection(_settlementDatabase.ConnectionString);
        await connection.OpenAsync();

        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM ledger_entries WHERE booking_id = @id",
            connection);
        command.Parameters.AddWithValue("id", bookingId);

        var ledgerRows = (long)(await command.ExecuteScalarAsync())!;
        Assert.Equal(1, ledgerRows);
    }

    private static async Task<long> WaitForAsync(Func<Task<long>> read, long expected, int attempts = 20)
    {
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            if (await read() == expected)
            {
                return expected;
            }

            await Task.Delay(100);
        }

        return await read();
    }

    private static byte[] ItemUpsertedBody(Guid itemId, DateTimeOffset now)
    {
        var envelope = new
        {
            eventId = Guid.NewGuid(),
            type = "item.upserted",
            schemaVersion = 1,
            occurredAt = now,
            producer = "catalog",
            traceId = "k4-test",
            payload = new
            {
                itemId,
                marketId = "DE",
                title = "K4 test ürünü",
                vendorId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"),
                price = new { amount = 45.00m, currency = "EUR" },
                imageUrl = (string?)null,
                updatedAt = now,
            },
        };

        return JsonSerializer.SerializeToUtf8Bytes(envelope, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }

    private static byte[] BookingConfirmedBody(Guid bookingId, DateTimeOffset now)
    {
        var envelope = new
        {
            eventId = Guid.NewGuid(),
            type = "booking.confirmed",
            schemaVersion = 1,
            occurredAt = now,
            producer = "booking",
            traceId = "k4-test",
            payload = new
            {
                bookingId,
                itemId = Guid.NewGuid(),
                customerId = Guid.NewGuid(),
                vendorId = Guid.NewGuid(),
                marketId = "DE",
                period = new { start = now, end = now.AddHours(2) },
                total = new { amount = 45.00m, currency = "EUR" },
            },
        };

        return JsonSerializer.SerializeToUtf8Bytes(envelope, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }

    /// <summary>Search + Settlement modülleri; tüketiciler broker'a bağlanmaz (elle beslenir).</summary>
    public sealed class ConsumerFactory : WebApplicationFactory<Program>
    {
        private readonly string _mongoConnectionString;
        private readonly string _mongoDatabaseName;
        private readonly string _settlementConnectionString;

        public ConsumerFactory(
            string mongoConnectionString,
            string mongoDatabaseName,
            string settlementConnectionString)
        {
            _mongoConnectionString = mongoConnectionString;
            _mongoDatabaseName = mongoDatabaseName;
            _settlementConnectionString = settlementConnectionString;

            using var client = CreateClient();
            using var response = client.GetAsync("/health/ready").GetAwaiter().GetResult();
            response.EnsureSuccessStatusCode();

            using var payload = JsonDocument.Parse(
                response.Content.ReadAsStringAsync().GetAwaiter().GetResult());

            var modules = payload.RootElement
                .GetProperty("modules")
                .EnumerateArray()
                .Select(element => element.GetString() ?? string.Empty)
                .ToArray();

            Assert.Equal(["Search", "Settlement"], modules);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("Modules:Enabled:0", "Search");
            builder.UseSetting("Modules:Enabled:1", "Settlement");

            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Search"] = _mongoConnectionString,
                    ["Search:DatabaseName"] = _mongoDatabaseName,
                    ["Search:ConsumerEnabled"] = "false",
                    ["Search:BackfillOnStartup"] = "false",
                    ["ConnectionStrings:Settlement"] = _settlementConnectionString,
                    ["Settlement:ConsumerEnabled"] = "false",
                    ["Outbox:Enabled"] = "false",
                }));
        }
    }
}

/// <summary>Host testleri için tek kullanımlık Postgres veritabanı (diğer test projeleriyle aynı desen).</summary>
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
        var external = Environment.GetEnvironmentVariable("KIRALA_TEST_DB")
            ?? throw new InvalidOperationException(
                "KIRALA_TEST_DB tanımlı değil. Testler mevcut bir Postgres'e bağlanır (sessiz skip yasak).");

        var databaseName = prefix + "_test_" + Guid.NewGuid().ToString("N")[..12];
        var admin = new NpgsqlConnectionStringBuilder(external) { Database = AdminDatabase, CommandTimeout = 120 };

        await using (var connection = new NpgsqlConnection(admin.ConnectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{databaseName}\"", connection);
            await create.ExecuteNonQueryAsync(cancellationToken);
        }

        var target = new NpgsqlConnectionStringBuilder(external) { Database = databaseName, CommandTimeout = 120 };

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
