using System.Text.Json;
using Catalog.Api.Items;

namespace Catalog.Api.Outbox;

/// <summary>
/// P20-A (D-P25-3): <c>docs/contracts/events/item-deleted.v1.json</c> zarfı. Yumuşak silmede
/// <c>item.upserted</c> ile aynı transaction'da yazılır; alan kümesi sözleşmeyle birebir aynıdır
/// (additionalProperties=false).
/// </summary>
public static class ItemDeletedEvent
{
    public const string Type = "item.deleted";
    public const int SchemaVersion = 1;
    public const string Producer = "catalog";

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Serialize(Envelope envelope) => JsonSerializer.Serialize(envelope, Options);

    public static Envelope Create(
        Guid eventId,
        Item item,
        DateTimeOffset deletedAt,
        string traceId,
        DateTimeOffset occurredAt)
        => new(
            eventId,
            Type,
            SchemaVersion,
            occurredAt,
            Producer,
            traceId,
            new Payload(item.Id, item.Market, item.VendorId, deletedAt));

    public sealed record Envelope(
        Guid EventId,
        string Type,
        int SchemaVersion,
        DateTimeOffset OccurredAt,
        string Producer,
        string TraceId,
        Payload Payload);

    public sealed record Payload(
        Guid ItemId,
        string MarketId,
        Guid VendorId,
        DateTimeOffset DeletedAt);
}
