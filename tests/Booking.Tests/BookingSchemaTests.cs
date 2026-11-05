using Booking.Tests.Infrastructure;
using Npgsql;

namespace Booking.Tests;

/// <summary>
/// DoD: <c>bookings</c>, <c>booking_events</c>, <c>outbox</c> şeması gerçek Postgres'te doğrulanır
/// (migration'ın uygulandığı geçici test veritabanı üzerinden).
/// </summary>
[Collection("booking-db")]
public class BookingSchemaTests(BookingFixture fixture)
{
    [Fact]
    public async Task Sema_bookings_booking_events_outbox_gercek_postgres()
    {
        await using var connection = new NpgsqlConnection(fixture.Database.ConnectionString);
        await connection.OpenAsync();

        var tables = await QueryStringsAsync(
            connection,
            "SELECT table_name FROM information_schema.tables WHERE table_schema = 'public'");

        Assert.Contains("bookings", tables);
        Assert.Contains("booking_events", tables);
        Assert.Contains("outbox", tables);

        // Para: numeric(18,2); currency char(3); market text.
        Assert.Equal(
            "numeric",
            await ScalarAsync(connection, "SELECT data_type FROM information_schema.columns WHERE table_name = 'bookings' AND column_name = 'total_amount'"));
        Assert.Equal(
            "18",
            await ScalarAsync(connection, "SELECT numeric_precision::text FROM information_schema.columns WHERE table_name = 'bookings' AND column_name = 'total_amount'"));
        Assert.Equal(
            "2",
            await ScalarAsync(connection, "SELECT numeric_scale::text FROM information_schema.columns WHERE table_name = 'bookings' AND column_name = 'total_amount'"));
        Assert.Equal(
            "numeric",
            await ScalarAsync(connection, "SELECT data_type FROM information_schema.columns WHERE table_name = 'bookings' AND column_name = 'daily_amount'"));
        Assert.Equal(
            "character",
            await ScalarAsync(connection, "SELECT data_type FROM information_schema.columns WHERE table_name = 'bookings' AND column_name = 'currency'"));
        Assert.Equal(
            "3",
            await ScalarAsync(connection, "SELECT character_maximum_length::text FROM information_schema.columns WHERE table_name = 'bookings' AND column_name = 'currency'"));
        Assert.Equal(
            "text",
            await ScalarAsync(connection, "SELECT data_type FROM information_schema.columns WHERE table_name = 'bookings' AND column_name = 'market'"));

        // Check constraint'ler ve idempotency unique index'i.
        var checks = await QueryStringsAsync(
            connection,
            "SELECT conname FROM pg_constraint WHERE conrelid = 'bookings'::regclass AND contype = 'c'");

        Assert.Contains("ck_bookings_period", checks);
        Assert.Contains("ck_bookings_days", checks);

        var uniqueIndex = await ScalarAsync(
            connection,
            "SELECT indexdef FROM pg_indexes WHERE schemaname = 'public' AND tablename = 'bookings' AND indexname = 'ux_bookings_customer_idempotency_key'");

        Assert.NotNull(uniqueIndex);
        Assert.True(uniqueIndex!.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase));
        Assert.True(uniqueIndex.Contains("customer_id", StringComparison.OrdinalIgnoreCase));
        Assert.True(uniqueIndex.Contains("idempotency_key", StringComparison.OrdinalIgnoreCase));

        // JSONB payload + outbox yayın durumu.
        Assert.Equal(
            "jsonb",
            await ScalarAsync(connection, "SELECT data_type FROM information_schema.columns WHERE table_name = 'booking_events' AND column_name = 'payload'"));
        Assert.Equal(
            "jsonb",
            await ScalarAsync(connection, "SELECT data_type FROM information_schema.columns WHERE table_name = 'outbox' AND column_name = 'payload'"));
        Assert.Equal(
            "YES",
            await ScalarAsync(connection, "SELECT is_nullable FROM information_schema.columns WHERE table_name = 'outbox' AND column_name = 'published_at'"));
        Assert.Equal(
            "YES",
            await ScalarAsync(connection, "SELECT is_identity FROM information_schema.columns WHERE table_name = 'booking_events' AND column_name = 'id'"));
    }

    private static async Task<string?> ScalarAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return (await command.ExecuteScalarAsync())?.ToString();
    }

    private static async Task<List<string>> QueryStringsAsync(NpgsqlConnection connection, string sql)
    {
        var values = new List<string>();

        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }
}
