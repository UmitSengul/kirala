using System.Text.Json;
using Kirala.Messaging.Consumer;
using Microsoft.Extensions.Logging;

namespace Search.Api.Events;

/// <summary>
/// P20-A (D-P25-4): tek kuyruk (<c>item.*</c>) iki olay tipi taşıdığı için paylaşılan
/// <see cref="IConsumerHandler"/> bir dağıtıcıdır. Zarfın <c>type</c> alanı işleyiciyi seçer;
/// bilinmeyen/bozuk tip kalıcı hatadır ve mevcut yeniden deneme + DLQ davranışına düşer
/// (sonsuz retry yok: metin <c>code</c> ile loglanır ve <c>x-reason</c>'a girer).
/// </summary>
public sealed class ItemEventDispatcher(
    ItemUpsertedHandler upsertedHandler,
    ItemDeletedHandler deletedHandler,
    ILogger<ItemEventDispatcher> logger) : IConsumerHandler
{
    public const string UnknownTypeCode = "search.event.unknown_type";
    public const string InvalidPayloadCode = "search.event.invalid_payload";

    public Task<ConsumerHandlingResult> HandleAsync(
        ReadOnlyMemory<byte> body,
        CancellationToken cancellationToken)
    {
        var type = ReadType(body);

        switch (type)
        {
            case ItemUpsertedHandler.EventType:
                return upsertedHandler.HandleAsync(body, cancellationToken);

            case ItemDeletedHandler.EventType:
                return deletedHandler.HandleAsync(body, cancellationToken);

            default:
                logger.LogWarning("{Code} type={Type}", UnknownTypeCode, type ?? "<missing>");
                throw new InvalidOperationException(
                    $"{UnknownTypeCode}: unsupported item event type '{type ?? "<missing>"}'.");
        }
    }

    private static string? ReadType(ReadOnlyMemory<byte> body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);

            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("type", out var type)
                && type.ValueKind == JsonValueKind.String)
            {
                return type.GetString();
            }

            return null;
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException(
                $"{InvalidPayloadCode}: item event body is not valid JSON.",
                exception);
        }
    }
}
