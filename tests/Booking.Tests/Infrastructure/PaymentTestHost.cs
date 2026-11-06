extern alias paymentapi;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Booking.Tests.Infrastructure;

/// <summary>
/// P5-B AC-13/14/15: **gerçek** Payment servisi in-process TestServer + kendi geçici
/// veritabanı (<c>payment_test_*</c>). Sağlayıcı simüle, outbox arka planı kapalıdır.
/// </summary>
public sealed class PaymentTestHost : IAsyncDisposable
{
    private readonly TempDatabase _database;
    private readonly WebApplicationFactory<paymentapi::Program> _factory;

    private PaymentTestHost(TempDatabase database)
    {
        _database = database;
        _factory = new WebApplicationFactory<paymentapi::Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Payment"] = database.ConnectionString,
                    ["Payment:Provider:Mode"] = "simulated",
                    ["Outbox:Enabled"] = "false",
                    // P6-C1: Booking'in gönderdiği servis token'ı gerçek RS256 yoluyla doğrulanır;
                    // test anahtarı/imza anahtarı Booking testleriyle ortaktır.
                    ["Auth:Issuer"] = TestTokens.Issuer,
                    ["Auth:Audience"] = BookingApiFactoryPaymentExtensions.PaymentAudience,
                    ["Auth:TestSigningKeyPem"] = TestTokens.PublicKeyPem,
                }));
        });
    }

    public TestServer Server => _factory.Server;

    public string ConnectionString => _database.ConnectionString;

    public static async Task<PaymentTestHost> StartAsync(CancellationToken cancellationToken = default)
    {
        var database = await TempDatabase.CreateAsync("payment", cancellationToken);
        await MigrateAsync(database.ConnectionString, cancellationToken);

        return new PaymentTestHost(database);
    }

    public async Task<PaymentRow?> FindPaymentByBookingAsync(
        Guid bookingId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = new NpgsqlCommand(
            """
            SELECT id, status, idempotency_key, amount, currency
            FROM payments
            WHERE booking_id = @booking_id
            ORDER BY created_at
            LIMIT 1
            """,
            connection);
        command.Parameters.AddWithValue("booking_id", bookingId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new PaymentRow(
            reader.GetGuid(0),
            reader.GetString(1),
            reader.GetGuid(2),
            reader.GetDecimal(3),
            reader.GetString(4));
    }

    public async Task<IReadOnlyList<RefundRow>> GetRefundsAsync(
        Guid paymentId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = new NpgsqlCommand(
            """
            SELECT id, payment_id, status, amount, currency, idempotency_key, reason
            FROM refunds
            WHERE payment_id = @payment_id
            ORDER BY created_at
            """,
            connection);
        command.Parameters.AddWithValue("payment_id", paymentId);

        var refunds = new List<RefundRow>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            refunds.Add(new RefundRow(
                reader.GetGuid(0),
                reader.GetGuid(1),
                reader.GetString(2),
                reader.GetDecimal(3),
                reader.GetString(4),
                reader.GetGuid(5),
                reader.GetString(6)));
        }

        return refunds;
    }

    public async Task<IReadOnlyList<string>> GetOutboxPayloadsAsync(
        CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = new NpgsqlCommand(
            "SELECT payload::text FROM outbox ORDER BY occurred_at",
            connection);

        var payloads = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            payloads.Add(reader.GetString(0));
        }

        return payloads;
    }

    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _database.DisposeAsync();
    }

    private static async Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        var options = new DbContextOptionsBuilder<paymentapi::Payment.Api.Data.PaymentDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        await using var db = new paymentapi::Payment.Api.Data.PaymentDbContext(options);
        await db.Database.MigrateAsync(cancellationToken);
    }
}

public sealed record PaymentRow(
    Guid Id,
    string Status,
    Guid IdempotencyKey,
    decimal Amount,
    string Currency);

public sealed record RefundRow(
    Guid Id,
    Guid PaymentId,
    string Status,
    decimal Amount,
    string Currency,
    Guid IdempotencyKey,
    string Reason);
