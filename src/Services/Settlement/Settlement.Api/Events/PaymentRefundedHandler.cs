using Kirala.Messaging.Consumer;
using Microsoft.Extensions.Logging;
using Settlement.Api.Events;
using Settlement.Api.Ledger;
using Settlement.Api.Metrics;

namespace Settlement.Api.Events;

/// <summary>AC-3/AC-6: <c>payment.refunded</c> işleyicisi; ters kayıt + log + sayaç.</summary>
public sealed class PaymentRefundedHandler(
    RefundLedger ledger,
    SettlementMetrics metrics,
    ILogger<PaymentRefundedHandler> logger) : IConsumerHandler
{
    public const string EventType = "payment.refunded";

    public async Task<ConsumerHandlingResult> HandleAsync(
        ReadOnlyMemory<byte> body,
        CancellationToken cancellationToken)
    {
        var envelope = SettlementEventSerializer.Deserialize<PaymentRefundedEnvelope>(body, EventType);

        SettlementEventValidation.ValidatePaymentRefunded(envelope);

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

        metrics.RecordRefund();

        var payload = envelope.Payload!;
        logger.LogInformation(
            "settlement.refund_recorded eventId={EventId} bookingId={BookingId} refundId={RefundId} " +
            "amount={Amount} currency={Currency}",
            envelope.EventId,
            payload.BookingId,
            payload.RefundId,
            payload.Amount!.Amount,
            payload.Amount.Currency);

        return result;
    }
}
