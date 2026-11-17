using Microsoft.EntityFrameworkCore;
using Npgsql;
using Payment.Api.Data;

namespace Booking.Tests.Infrastructure;

/// <summary>
/// K4: Payment süreç içi olduğu için Payment "host"u yoktur; testler yalnız geçici veritabanını
/// paylaşır. Booking host'u <c>ConnectionStrings:Payment</c> ile buraya yönlendirilir; gerçek
/// <c>PaymentServiceAdapter</c> bu şemayı kullanır. Ad "Host" tarihsel; API'yi korur.
/// </summary>
public sealed class PaymentTestHost : IAsyncDisposable
{
    private readonly TempDatabase _database;

    private PaymentTestHost(TempDatabase database) => _database = database;

    public string ConnectionString => _database.ConnectionString;

    public static async Task<PaymentTestHost> StartAsync(CancellationToken cancellationToken = default)
    {
        var database = await TempDatabase.CreateAsync("payment", cancellationToken);

        var options = new DbContextOptionsBuilder<PaymentDbContext>()
            .UseNpgsql(database.ConnectionString)
            .Options;

        await using var db = new PaymentDbContext(options);
        await db.Database.MigrateAsync(cancellationToken);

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
            SELECT id, status, amount, currency, reason, idempotency_key
            FROM refunds
            WHERE payment_id = @payment_id
            ORDER BY created_at
            """,
            connection);
        command.Parameters.AddWithValue("payment_id", paymentId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var refunds = new List<RefundRow>();

        while (await reader.ReadAsync(cancellationToken))
        {
            refunds.Add(new RefundRow(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetDecimal(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetGuid(5)));
        }

        return refunds;
    }

    public async Task<IReadOnlyList<string>> GetOutboxPayloadsAsync(
        CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = new NpgsqlCommand(
            "SELECT payload FROM outbox ORDER BY occurred_at",
            connection);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var payloads = new List<string>();

        while (await reader.ReadAsync(cancellationToken))
        {
            payloads.Add(reader.GetString(0));
        }

        return payloads;
    }

    public ValueTask DisposeAsync() => _database.DisposeAsync();
}

public sealed record PaymentRow(
    Guid Id,
    string Status,
    Guid IdempotencyKey,
    decimal Amount,
    string Currency);

public sealed record RefundRow(
    Guid Id,
    string Status,
    decimal Amount,
    string Currency,
    string Reason,
    Guid IdempotencyKey);
