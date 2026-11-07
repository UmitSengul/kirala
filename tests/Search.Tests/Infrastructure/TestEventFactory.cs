using System.Text;
using System.Text.Json;

namespace Search.Tests.Infrastructure;

/// <summary><c>item-upserted.v1.json</c> ve <c>item-deleted.v1.json</c> zarflarını test için üretir.</summary>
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

    /// <summary>P20-A: <c>item.deleted</c> v1 zarfı (sözleşme alanları birebir).</summary>
    public static byte[] ItemDeleted(
        Guid eventId,
        Guid itemId,
        string marketId,
        DateTimeOffset deletedAt,
        Guid? vendorId = null)
    {
        var envelope = new
        {
            eventId,
            type = "item.deleted",
            schemaVersion = 1,
            occurredAt = deletedAt,
            producer = "catalog",
            traceId = "test-" + eventId.ToString("N")[..8],
            payload = new
            {
                itemId,
                marketId,
                vendorId = vendorId ?? Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"),
                deletedAt,
            },
        };

        return JsonSerializer.SerializeToUtf8Bytes(envelope, SerializerOptions);
    }

    /// <summary>D-P25-4: bilinmeyen zarf tipi (dağıtıcı hatası → DLQ).</summary>
    public static byte[] UnknownType(Guid eventId) =>
        JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                eventId,
                type = "item.renamed",
                schemaVersion = 1,
                occurredAt = DateTimeOffset.UnixEpoch,
                producer = "catalog",
                traceId = "test-" + eventId.ToString("N")[..8],
                payload = new { itemId = Guid.NewGuid(), marketId = "DE" },
            },
            SerializerOptions);

    /// <summary>Deserialize edilemeyen/geçersiz zarf: DLQ testinin zehiri.</summary>
    public static byte[] Poison() =>
        Encoding.UTF8.GetBytes("{\"eventId\":\"not-a-guid\",\"payload\":");
}
