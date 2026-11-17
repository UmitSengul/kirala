using Kirala.Messaging.Consumer;
using Microsoft.Extensions.Logging;
using Settlement.Api.Events;
using Settlement.Api.Ledger;
using Settlement.Api.Metrics;

namespace Settlement.Api.Events;

/// <summary>AC-1/AC-6: <c>booking.confirmed</c> işleyicisi; log + sayaç sonucu bildirir.</summary>
public sealed class BookingConfirmedHandler(
    SaleLedger ledger,
    SettlementMetrics metrics,
    ILogger<BookingConfirmedHandler> logger) : IConsumerHandler
{
    public const string EventType = "booking.confirmed";

    public async Task<ConsumerHandlingResult> HandleAsync(
        ReadOnlyMemory<byte> body,
        CancellationToken cancellationToken)
    {
        var envelope = SettlementEventSerializer.Deserialize<BookingConfirmedEnvelope>(body, EventType);

        SettlementEventValidation.ValidateBookingConfirmed(envelope);

        var result = await ledger.RecordAsync(envelope, cancellationToken);

        if (result == ConsumerHandlingResult.Duplicate)
        {
            metrics.RecordDuplicate();
            logger.LogInformation(
                "settlement.event_duplicate eventId={EventId} type={Type}",
                envelope.EventId,
                EventType);

            return result;
        }

        metrics.RecordSale();

        var payload = envelope.Payload!;
        logger.LogInformation(
            "settlement.sale_recorded eventId={EventId} bookingId={BookingId} vendorId={VendorId} " +
            "marketId={MarketId} gross={Gross} currency={Currency}",
            envelope.EventId,
            payload.BookingId,
            payload.VendorId,
            payload.MarketId,
            payload.Total!.Amount,
            payload.Total.Currency);

        return result;
    }
}
