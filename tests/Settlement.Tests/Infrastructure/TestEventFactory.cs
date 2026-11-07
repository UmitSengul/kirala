using System.Text;
using System.Text.Json;

namespace Settlement.Tests.Infrastructure;

/// <summary><c>booking.confirmed</c> / <c>payment.refunded</c> v1 zarflarını sözleşmeye göre üretir.</summary>
public static class TestEventFactory
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public static readonly Guid DefaultVendorId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");

    public static readonly Guid DefaultItemId = Guid.Parse("11111111-1111-1111-1111-111111111101");

    public static byte[] BookingConfirmed(
        Guid eventId,
        Guid bookingId,
        decimal amount,
        string currency,
        string marketId = "DE",
        Guid? vendorId = null,
        Guid? itemId = null,
        DateTimeOffset? occurredAt = null)
    {
        var start = occurredAt ?? new DateTimeOffset(2026, 11, 8, 10, 0, 0, TimeSpan.Zero);
        var envelope = new
        {
            eventId,
            type = "booking.confirmed",
            schemaVersion = 1,
            occurredAt = start,
            producer = "booking",
            traceId = "test-" + eventId.ToString("N")[..8],
            payload = new
            {
                bookingId,
                itemId = itemId ?? DefaultItemId,
                customerId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001"),
                vendorId = vendorId ?? DefaultVendorId,
                marketId,
                period = new { start, end = start.AddHours(2) },
                total = new { amount, currency },
            },
        };

        return JsonSerializer.SerializeToUtf8Bytes(envelope, SerializerOptions);
    }

    public static byte[] PaymentRefunded(
        Guid eventId,
        Guid bookingId,
        decimal amount,
        decimal refundedAmount,
        decimal remainingAmount,
        string currency = "EUR",
        Guid? refundId = null,
        string reason = "customer_cancelled",
        DateTimeOffset? occurredAt = null)
    {
        var envelope = new
        {
            eventId,
            type = "payment.refunded",
            schemaVersion = 1,
            occurredAt = occurredAt ?? new DateTimeOffset(2026, 11, 8, 12, 0, 0, TimeSpan.Zero),
            producer = "payment",
            traceId = "test-" + eventId.ToString("N")[..8],
            payload = new
            {
                paymentId = Guid.Parse("cccccccc-0000-0000-0000-000000000001"),
                refundId = refundId ?? Guid.NewGuid(),
                bookingId,
                customerId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001"),
                amount = new { amount, currency },
                refundedAmount = new { amount = refundedAmount, currency },
                remainingAmount = new { amount = remainingAmount, currency },
                reason,
            },
        };

        return JsonSerializer.SerializeToUtf8Bytes(envelope, SerializerOptions);
    }

    public static byte[] PaymentCaptured(
        Guid eventId,
        Guid bookingId,
        decimal amount,
        string currency = "EUR")
    {
        var envelope = new
        {
            eventId,
            type = "payment.captured",
            schemaVersion = 1,
            occurredAt = new DateTimeOffset(2026, 11, 8, 10, 5, 0, TimeSpan.Zero),
            producer = "payment",
            traceId = "test-" + eventId.ToString("N")[..8],
            payload = new
            {
                paymentId = Guid.Parse("cccccccc-0000-0000-0000-000000000001"),
                bookingId,
                customerId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001"),
                amount = new { amount, currency },
                providerReference = "sim-" + eventId.ToString("N")[..8],
            },
        };

        return JsonSerializer.SerializeToUtf8Bytes(envelope, SerializerOptions);
    }

    /// <summary>AC-7: zarf tipi desteklenmiyor; dağıtıcı kalıcı hata fırlatır.</summary>
    public static byte[] UnknownType(Guid eventId)
        => JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                eventId,
                type = "settlement.unknown",
                schemaVersion = 1,
                occurredAt = DateTimeOffset.UnixEpoch,
                producer = "booking",
                traceId = "test-" + eventId.ToString("N")[..8],
                payload = new { bookingId = Guid.NewGuid() },
            },
            SerializerOptions);

    public static byte[] Poison()
        => Encoding.UTF8.GetBytes("{\"eventId\":\"not-a-guid\",\"payload\":");
}
