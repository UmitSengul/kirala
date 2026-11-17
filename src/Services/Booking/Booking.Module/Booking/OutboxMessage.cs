namespace Booking.Api.Booking;

/// <summary>
/// Dışarıya duyurulacak olayın outbox kaydı (D-P3-9). P3a yalnız yazar; yayıncı P3b'dedir.
/// <c>Id</c> aynı zamanda olay zarfındaki <c>eventId</c>'dir.
/// </summary>
public sealed class OutboxMessage
{
    public Guid Id { get; set; }

    public string Type { get; set; } = string.Empty;

    /// <summary>JSONB; <c>booking.confirmed</c>/<c>booking.cancelled</c> v1 zarfı.</summary>
    public string Payload { get; set; } = string.Empty;

    public DateTimeOffset OccurredAt { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }

    public int Attempts { get; set; }
}
