using System.Text.Json;
using Catalog.Api.Items;

namespace Catalog.Api.Outbox;

/// <summary>
/// D-P4-2: <c>docs/contracts/events/item-upserted.v1.json</c> zarfı. Tam anlık görüntü taşır;
/// alan kümesi sözleşmeyle birebir aynıdır (additionalProperties=false).
/// </summary>
public static class ItemUpsertedEvent
{
    public const string Type = "item.upserted";
    public const int SchemaVersion = 1;
    public const string Producer = "catalog";

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Serialize(Envelope envelope) => JsonSerializer.Serialize(envelope, Options);

    public static Envelope Create(
        Guid eventId,
        Item item,
        string traceId,
        DateTimeOffset occurredAt)
        => new(
            eventId,
            Type,
            SchemaVersion,
            occurredAt,
            Producer,
            traceId,
            new Payload(
                item.Id,
                item.Market,
                item.Title,
                item.VendorId,
                new Price(item.Amount, item.Currency),
                item.ImageUrl,
                item.UpdatedAt));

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
        string Title,
        Guid VendorId,
        Price Price,
        string? ImageUrl,
        DateTimeOffset UpdatedAt);

    public sealed record Price(decimal Amount, string Currency);
}
