using System.Text.Json;
using Kirala.Messaging.Consumer;
using Microsoft.Extensions.Logging;

namespace Settlement.Api.Events;

/// <summary>
/// D-P26-7: tek kuyruk iki olay tipi taşır; zarfın <c>type</c> alanı işleyiciyi seçer
/// (P20-A Search deseni). Bilinmeyen/bozuk tip kalıcı hatadır: mevcut yeniden deneme + DLQ
/// davranışına düşer (AC-7).
/// </summary>
public sealed class SettlementEventDispatcher(
    BookingConfirmedHandler bookingConfirmedHandler,
    PaymentRefundedHandler paymentRefundedHandler,
    ILogger<SettlementEventDispatcher> logger) : IConsumerHandler
{
    public const string UnknownTypeCode = "settlement.event.unknown_type";
    public const string InvalidPayloadCode = "settlement.event.invalid_payload";

    public Task<ConsumerHandlingResult> HandleAsync(
        ReadOnlyMemory<byte> body,
        CancellationToken cancellationToken)
    {
        var type = ReadType(body);

        switch (type)
        {
            case BookingConfirmedHandler.EventType:
                return bookingConfirmedHandler.HandleAsync(body, cancellationToken);

            case PaymentRefundedHandler.EventType:
                return paymentRefundedHandler.HandleAsync(body, cancellationToken);

            default:
                logger.LogWarning("{Code} type={Type}", UnknownTypeCode, type ?? "<missing>");
                throw new InvalidOperationException(
                    $"{UnknownTypeCode}: desteklenmeyen settlement olay tipi '{type ?? "<missing>"}'.");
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
                $"{InvalidPayloadCode}: settlement olayı geçerli JSON değil.",
                exception);
        }
    }
}
