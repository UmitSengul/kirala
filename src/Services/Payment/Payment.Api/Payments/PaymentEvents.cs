using System.Text.Json;

namespace Payment.Api.Payments;

/// <summary><c>payment.captured</c> / <c>payment.refunded</c> zarfının <c>amount</c> alanı.</summary>
public sealed record EventMoney(decimal Amount, string Currency);

/// <summary>Ortak olay zarfı (D-P5-7): eventId, type, schemaVersion, occurredAt, producer, traceId, payload.</summary>
public sealed record PaymentEventEnvelope<TPayload>(
    Guid EventId,
    string Type,
    int SchemaVersion,
    DateTimeOffset OccurredAt,
    string Producer,
    string TraceId,
    TPayload Payload);

public sealed record PaymentCapturedPayload(
    Guid PaymentId,
    Guid BookingId,
    Guid CustomerId,
    EventMoney Amount,
    string ProviderReference);

/// <summary>
/// D-P17-6 (v1 additive): <c>amount</c> bu iadenin tutarı, <c>refundedAmount</c> kümülatif iade,
/// <c>remainingAmount</c> kalan bakiyedir. Para alanları <c>amount + currency</c> taşır.
/// </summary>
public sealed record PaymentRefundedPayload(
    Guid PaymentId,
    Guid RefundId,
    Guid BookingId,
    Guid CustomerId,
    EventMoney Amount,
    EventMoney RefundedAmount,
    EventMoney RemainingAmount,
    string Reason);

/// <summary>Olay zarfını üreten yardımcı. Zarf outbox gövdesine doğrudan yazılır.</summary>
public static class PaymentEvents
{
    public const string Producer = "payment";
    public const int SchemaVersion = 1;

    public const string CapturedType = "payment.captured";
    public const string RefundedType = "payment.refunded";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static PaymentEventRecord Captured(Payment payment, string traceId, DateTimeOffset occurredAt)
        => Record(
            CapturedType,
            new PaymentCapturedPayload(
                payment.Id,
                payment.BookingId,
                payment.CustomerId,
                new EventMoney(payment.Amount, payment.Currency),
                payment.ProviderReference
                    ?? throw new InvalidOperationException("Capture edilen ödemede providerReference yok.")),
            traceId,
            occurredAt);

    public static PaymentEventRecord Refunded(
        Payment payment,
        Refund refund,
        decimal refundedAmount,
        decimal remainingAmount,
        string traceId,
        DateTimeOffset occurredAt)
        => Record(
            RefundedType,
            new PaymentRefundedPayload(
                payment.Id,
                refund.Id,
                payment.BookingId,
                payment.CustomerId,
                new EventMoney(refund.Amount, refund.Currency),
                new EventMoney(refundedAmount, refund.Currency),
                new EventMoney(remainingAmount, refund.Currency),
                refund.Reason),
            traceId,
            occurredAt);

    private static PaymentEventRecord Record<T>(
        string type,
        T payload,
        string traceId,
        DateTimeOffset occurredAt)
    {
        var envelope = new PaymentEventEnvelope<T>(
            Guid.NewGuid(),
            type,
            SchemaVersion,
            occurredAt,
            Producer,
            traceId,
            payload);

        return new PaymentEventRecord(
            envelope.EventId,
            type,
            occurredAt,
            JsonSerializer.Serialize(envelope, JsonOptions));
    }
}

/// <summary>Yazılacak olayın zarfı: eventId outbox PK'sı, JSON outbox satırına aynen gider.</summary>
public sealed record PaymentEventRecord(
    Guid EventId,
    string Type,
    DateTimeOffset OccurredAt,
    string Json);
