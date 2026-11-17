using System.Text.Json;

namespace Booking.Api.Booking;

/// <summary>booking.confirmed / booking.cancelled zarfının <c>period</c> alanı.</summary>
public sealed record EventPeriod(DateTimeOffset Start, DateTimeOffset End);

/// <summary>booking.confirmed / booking.cancelled zarfının <c>total</c> alanı.</summary>
public sealed record EventMoney(decimal Amount, string Currency);

/// <summary>Ortak olay zarfı (D-P3-11): eventId, type, schemaVersion, occurredAt, producer, traceId, payload.</summary>
public sealed record BookingEventEnvelope<TPayload>(
    Guid EventId,
    string Type,
    int SchemaVersion,
    DateTimeOffset OccurredAt,
    string Producer,
    string TraceId,
    TPayload Payload);

public sealed record BookingConfirmedPayload(
    Guid BookingId,
    Guid ItemId,
    Guid CustomerId,
    Guid VendorId,
    string MarketId,
    EventPeriod Period,
    EventMoney Total);

public sealed record BookingCancelledPayload(
    Guid BookingId,
    Guid ItemId,
    Guid CustomerId,
    Guid VendorId,
    string MarketId,
    EventPeriod Period,
    EventMoney Total,
    string Reason);

/// <summary><c>booking.created</c> için sözleşme yok; yalnız iç olay kaydında kullanılır (D-P3-11).</summary>
public sealed record BookingCreatedPayload(
    Guid BookingId,
    Guid ItemId,
    Guid CustomerId,
    string MarketId,
    EventPeriod Period,
    EventMoney Total);

/// <summary>Telafi çağrısı başarısız olduğunda yazılan iç olay (P3b reaper konusu).</summary>
public sealed record CompensationFailedPayload(Guid BookingId, string Step, string Detail);

/// <summary>Olay zarfını üreten yardımcı. Aynı JSON hem <c>booking_events</c> hem <c>outbox</c> satırına yazılır.</summary>
public static class BookingEvents
{
    public const string Producer = "booking";
    public const int SchemaVersion = 1;

    public const string CreatedType = "booking.created";
    public const string ConfirmedType = "booking.confirmed";
    public const string CancelledType = "booking.cancelled";
    public const string CompensationFailedType = "booking.compensation_failed";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static BookingEventRecord Created(Booking booking, string traceId, DateTimeOffset occurredAt)
        => Record(
            CreatedType,
            new BookingCreatedPayload(
                booking.Id,
                booking.ItemId,
                booking.CustomerId,
                booking.Market,
                Period(booking),
                Total(booking)),
            traceId,
            occurredAt);

    public static BookingEventRecord Confirmed(Booking booking, string traceId, DateTimeOffset occurredAt)
        => Record(
            ConfirmedType,
            new BookingConfirmedPayload(
                booking.Id,
                booking.ItemId,
                booking.CustomerId,
                booking.VendorId,
                booking.Market,
                Period(booking),
                Total(booking)),
            traceId,
            occurredAt);

    public static BookingEventRecord Cancelled(
        Booking booking,
        string reason,
        string traceId,
        DateTimeOffset occurredAt)
        => Record(
            CancelledType,
            new BookingCancelledPayload(
                booking.Id,
                booking.ItemId,
                booking.CustomerId,
                booking.VendorId,
                booking.Market,
                Period(booking),
                Total(booking),
                reason),
            traceId,
            occurredAt);

    public static BookingEventRecord CompensationFailed(
        Booking booking,
        string step,
        string detail,
        string traceId,
        DateTimeOffset occurredAt)
        => Record(
            CompensationFailedType,
            new CompensationFailedPayload(booking.Id, step, detail),
            traceId,
            occurredAt);

    private static EventPeriod Period(Booking booking) => new(booking.PeriodStart, booking.PeriodEnd);

    private static EventMoney Total(Booking booking) => new(booking.TotalAmount, booking.Currency);

    private static BookingEventRecord Record<T>(
        string type,
        T payload,
        string traceId,
        DateTimeOffset occurredAt)
    {
        var envelope = new BookingEventEnvelope<T>(
            Guid.NewGuid(),
            type,
            SchemaVersion,
            occurredAt,
            Producer,
            traceId,
            payload);

        return new BookingEventRecord(
            envelope.EventId,
            type,
            occurredAt,
            JsonSerializer.Serialize(envelope, JsonOptions));
    }
}

/// <summary>Yazılacak olayın zarfı: eventId outbox PK'sı, JSON iki tabloda da aynı.</summary>
public sealed record BookingEventRecord(
    Guid EventId,
    string Type,
    DateTimeOffset OccurredAt,
    string Json);
