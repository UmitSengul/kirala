using System.Text.Json;
using Kirala.Messaging.Consumer;
using Microsoft.Extensions.Logging;
using Search.Api.Data;
using Search.Api.Metrics;

namespace Search.Api.Events;

/// <summary>
/// P20-A (D-P25-4): <c>item.deleted</c> işleyicisi. Sıra: inbox kontrolü → <c>deletedAt</c> guard'lı
/// silme → inbox insert. Aynı <c>eventId</c> ikinci kez gelirse dokümana dokunulmaz.
/// </summary>
public sealed class ItemDeletedHandler(
    ItemIndexStore store,
    SearchMetrics metrics,
    TimeProvider timeProvider,
    ILogger<ItemDeletedHandler> logger) : IConsumerHandler
{
    public const string EventType = "item.deleted";
    public const int SchemaVersion = 1;
    public const string Producer = "catalog";

    private static readonly string[] SupportedMarkets = ["US", "DE", "TR", "RU"];

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public async Task<ConsumerHandlingResult> HandleAsync(
        ReadOnlyMemory<byte> body,
        CancellationToken cancellationToken)
    {
        var envelope = Deserialize(body);
        Validate(envelope);

        // Inbox'ta varsa işleme yok; ack ve duplicate metriği.
        if (await store.InboxContainsAsync(envelope.EventId, cancellationToken))
        {
            metrics.RecordInboxDuplicate();
            logger.LogInformation(
                "search.event.duplicate eventId={EventId} itemId={ItemId}",
                envelope.EventId,
                envelope.Payload!.ItemId);
            return ConsumerHandlingResult.Duplicate;
        }

        var payload = envelope.Payload!;
        var deleted = await store.DeleteAsync(payload.ItemId, payload.DeletedAt, cancellationToken);

        var inserted = await store.TryInsertInboxAsync(
            new InboxDocument
            {
                Id = envelope.EventId,
                Type = EventType,
                ItemId = payload.ItemId,
                ReceivedAt = timeProvider.GetUtcNow(),
            },
            cancellationToken);

        if (!inserted)
        {
            // Aynı olay eşzamanlı işlendi (yarış); silme idempotent ve guard'lı olduğu için zararsız.
            metrics.RecordInboxDuplicate();
            logger.LogInformation(
                "search.event.duplicate race eventId={EventId} itemId={ItemId}",
                envelope.EventId,
                payload.ItemId);
            return ConsumerHandlingResult.Duplicate;
        }

        // Metrik ancak silme + inbox tamamlandığında artar: "olay tamamen işlendi" sinyalidir.
        if (deleted)
        {
            metrics.RecordDeleted();
        }

        logger.LogInformation(
            "search.event.deleted eventId={EventId} itemId={ItemId} marketId={MarketId} applied={Applied}",
            envelope.EventId,
            payload.ItemId,
            payload.MarketId,
            deleted);

        return ConsumerHandlingResult.Processed;
    }

    private static ItemDeletedEnvelope Deserialize(ReadOnlyMemory<byte> body)
    {
        try
        {
            var envelope = JsonSerializer.Deserialize<ItemDeletedEnvelope>(body.Span, SerializerOptions);
            return envelope ?? throw new InvalidOperationException("item.deleted payload is empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException(
                "item.deleted payload is not valid JSON for the v1 envelope.",
                exception);
        }
    }

    private static void Validate(ItemDeletedEnvelope envelope)
    {
        if (envelope.EventId == Guid.Empty)
        {
            throw new InvalidOperationException("item.deleted payload has no eventId.");
        }

        if (!string.Equals(envelope.Type, EventType, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("item.deleted payload has an unexpected type.");
        }

        if (envelope.SchemaVersion != SchemaVersion)
        {
            throw new InvalidOperationException("item.deleted payload has an unexpected schemaVersion.");
        }

        if (!string.Equals(envelope.Producer, Producer, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("item.deleted payload has an unexpected producer.");
        }

        var payload = envelope.Payload
            ?? throw new InvalidOperationException("item.deleted payload is missing.");

        if (payload.ItemId == Guid.Empty)
        {
            throw new InvalidOperationException("item.deleted payload has no itemId.");
        }

        if (payload.MarketId is null
            || !SupportedMarkets.Contains(payload.MarketId, StringComparer.Ordinal))
        {
            throw new InvalidOperationException("item.deleted payload has an unknown marketId.");
        }

        if (payload.VendorId == Guid.Empty)
        {
            throw new InvalidOperationException("item.deleted payload has no vendorId.");
        }

        if (payload.DeletedAt == default)
        {
            throw new InvalidOperationException("item.deleted payload has no deletedAt.");
        }
    }
}
