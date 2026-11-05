namespace Booking.Api.Booking;

/// <summary>Kalıcı saga/domain olayı. Outbox satırıyla aynı transaction'da yazılır (D-P3-5).</summary>
public sealed class BookingEvent
{
    public long Id { get; set; }

    public Guid BookingId { get; set; }

    /// <summary>Örn. <c>booking.created</c>, <c>booking.confirmed</c>, <c>booking.compensation_failed</c>.</summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>JSONB; olay zarfı (eventId, type, schemaVersion, occurredAt, producer, traceId, payload).</summary>
    public string Payload { get; set; } = string.Empty;

    public DateTimeOffset OccurredAt { get; set; }
}
