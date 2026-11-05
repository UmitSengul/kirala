using System.Text.Json;
using Kirala.Messaging.Consumer;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using Search.Api.Data;
using Search.Api.Metrics;

namespace Search.Api.Events;

/// <summary>
/// D-P4-5: <c>item.upserted</c> işleyicisi. Sıra: inbox kontrolü → <c>updatedAt</c> guard'lı
/// upsert → inbox insert. Aynı <c>eventId</c> ikinci kez gelirse item'a dokunulmaz.
/// </summary>
public sealed class ItemUpsertedHandler(
    ItemIndexStore store,
    SearchMetrics metrics,
    TimeProvider timeProvider,
    ILogger<ItemUpsertedHandler> logger) : IConsumerHandler
{
    public const string EventType = "item.upserted";
    public const int SchemaVersion = 1;
    public const string Producer = "catalog";

    private static readonly string[] SupportedMarkets = ["US", "DE", "TR", "RU"];
    private static readonly string[] SupportedCurrencies = ["USD", "EUR", "TRY", "RUB"];

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public async Task<ConsumerHandlingResult> HandleAsync(
        ReadOnlyMemory<byte> body,
        CancellationToken cancellationToken)
    {
        var envelope = Deserialize(body);
        Validate(envelope);

        // D-P4-5: inbox'ta varsa işleme yok; ack ve duplicate metriği.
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
        var indexedAt = timeProvider.GetUtcNow();

        var document = new SearchItemDocument
        {
            Id = payload.ItemId,
            MarketId = payload.MarketId!,
            Title = payload.Title!,
            VendorId = payload.VendorId,
            Price = new SearchPriceDocument
            {
                Amount = new Decimal128(payload.Price!.Amount),
                Currency = payload.Price.Currency!,
            },
            ImageUrl = payload.ImageUrl,
            UpdatedAt = payload.UpdatedAt,
            IndexedAt = indexedAt,
        };

        var applied = await store.UpsertAsync(document, cancellationToken);

        var inserted = await store.TryInsertInboxAsync(
            new InboxDocument
            {
                Id = envelope.EventId,
                Type = EventType,
                ItemId = payload.ItemId,
                ReceivedAt = indexedAt,
            },
            cancellationToken);

        if (!inserted)
        {
            // Aynı olay eşzamanlı işlendi (yarış). İndeks yazımı idempotent ve guard'lı olduğu
            // için zararsızdır; ikinci işleme sayılmaz.
            metrics.RecordInboxDuplicate();
            logger.LogInformation(
                "search.event.duplicate race eventId={EventId} itemId={ItemId}",
                envelope.EventId,
                payload.ItemId);
            return ConsumerHandlingResult.Duplicate;
        }

        // Metrik ancak indeks + inbox tamamlandığında artar: testler ve operasyon bu sinyali
        // "olay tamamen işlendi" olarak okuyabilir (inbox insert'inden önce artmaz).
        if (applied)
        {
            metrics.RecordIndexed();
        }

        logger.LogInformation(
            "search.event.indexed eventId={EventId} itemId={ItemId} marketId={MarketId} applied={Applied}",
            envelope.EventId,
            payload.ItemId,
            payload.MarketId,
            applied);

        return ConsumerHandlingResult.Processed;
    }

    private static ItemUpsertedEnvelope Deserialize(ReadOnlyMemory<byte> body)
    {
        try
        {
            var envelope = JsonSerializer.Deserialize<ItemUpsertedEnvelope>(body.Span, SerializerOptions);
            return envelope ?? throw new InvalidOperationException("item.upserted payload is empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException(
                "item.upserted payload is not valid JSON for the v1 envelope.",
                exception);
        }
    }

    private static void Validate(ItemUpsertedEnvelope envelope)
    {
        if (envelope.EventId == Guid.Empty)
        {
            throw new InvalidOperationException("item.upserted payload has no eventId.");
        }

        if (!string.Equals(envelope.Type, EventType, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("item.upserted payload has an unexpected type.");
        }

        if (envelope.SchemaVersion != SchemaVersion)
        {
            throw new InvalidOperationException("item.upserted payload has an unexpected schemaVersion.");
        }

        if (!string.Equals(envelope.Producer, Producer, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("item.upserted payload has an unexpected producer.");
        }

        var payload = envelope.Payload
            ?? throw new InvalidOperationException("item.upserted payload is missing.");

        if (payload.ItemId == Guid.Empty)
        {
            throw new InvalidOperationException("item.upserted payload has no itemId.");
        }

        if (payload.MarketId is null
            || !SupportedMarkets.Contains(payload.MarketId, StringComparer.Ordinal))
        {
            throw new InvalidOperationException("item.upserted payload has an unknown marketId.");
        }

        if (string.IsNullOrWhiteSpace(payload.Title))
        {
            throw new InvalidOperationException("item.upserted payload has no title.");
        }

        if (payload.VendorId == Guid.Empty)
        {
            throw new InvalidOperationException("item.upserted payload has no vendorId.");
        }

        var price = payload.Price
            ?? throw new InvalidOperationException("item.upserted payload has no price.");

        if (price.Amount < 0)
        {
            throw new InvalidOperationException("item.upserted payload has a negative price.");
        }

        if (price.Currency is null
            || !SupportedCurrencies.Contains(price.Currency, StringComparer.Ordinal))
        {
            throw new InvalidOperationException("item.upserted payload has an unknown currency.");
        }

        if (payload.UpdatedAt == default)
        {
            throw new InvalidOperationException("item.upserted payload has no updatedAt.");
        }
    }
}
