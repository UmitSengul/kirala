namespace Settlement.Api.Events;

/// <summary><c>booking.confirmed</c> / <c>payment.refunded</c> zarfının para alanı.</summary>
public sealed record EventMoney(decimal Amount, string Currency);

/// <summary><c>booking.confirmed</c> zarfının <c>period</c> alanı (sözleşme gereği taşınır).</summary>
public sealed record EventPeriod(DateTimeOffset Start, DateTimeOffset End);

/// <summary><c>booking.confirmed</c> v1 gövdesi (docs/contracts/events/booking-confirmed.v1.json).</summary>
public sealed record BookingConfirmedPayload(
    Guid BookingId,
    Guid ItemId,
    Guid CustomerId,
    Guid VendorId,
    string? MarketId,
    EventPeriod? Period,
    EventMoney? Total);

/// <summary>Ortak olay zarfı; <c>type</c> alanı dağıtıcıyı seçer (D-P26-7).</summary>
public sealed record BookingConfirmedEnvelope(
    Guid EventId,
    string? Type,
    int SchemaVersion,
    DateTimeOffset OccurredAt,
    string? Producer,
    string? TraceId,
    BookingConfirmedPayload? Payload);

/// <summary><c>payment.refunded</c> v1 gövdesi (docs/contracts/events/payment-refunded.v1.json).</summary>
public sealed record PaymentRefundedPayload(
    Guid PaymentId,
    Guid RefundId,
    Guid BookingId,
    Guid CustomerId,
    EventMoney? Amount,
    EventMoney? RefundedAmount,
    EventMoney? RemainingAmount,
    string? Reason);

public sealed record PaymentRefundedEnvelope(
    Guid EventId,
    string? Type,
    int SchemaVersion,
    DateTimeOffset OccurredAt,
    string? Producer,
    string? TraceId,
    PaymentRefundedPayload? Payload);
