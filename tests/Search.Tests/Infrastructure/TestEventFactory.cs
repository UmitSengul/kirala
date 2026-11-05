using System.Text;
using System.Text.Json;

namespace Search.Tests.Infrastructure;

/// <summary><c>item-upserted.v1.json</c> zarfını test için üretir.</summary>
public static class TestEventFactory
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public static byte[] ItemUpserted(
        Guid eventId,
        Guid itemId,
        string marketId,
        string title,
        decimal amount,
        string currency,
        DateTimeOffset updatedAt,
        Guid? vendorId = null,
        string? imageUrl = null)
    {
        var envelope = new
        {
            eventId,
            type = "item.upserted",
            schemaVersion = 1,
            occurredAt = updatedAt,
            producer = "catalog",
            traceId = "test-" + eventId.ToString("N")[..8],
            payload = new
            {
                itemId,
                marketId,
                title,
                vendorId = vendorId ?? Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"),
                price = new { amount, currency },
                imageUrl,
                updatedAt,
            },
        };

        return JsonSerializer.SerializeToUtf8Bytes(envelope, SerializerOptions);
    }

    /// <summary>Deserialize edilemeyen/geçersiz zarf: DLQ testinin zehiri.</summary>
    public static byte[] Poison() =>
        Encoding.UTF8.GetBytes("{\"eventId\":\"not-a-guid\",\"payload\":");
}
