namespace Availability.Api.Availability;

/// <summary>Ekipman için süreli kilit. <c>period</c> DB'de generated column'dır, entity'de eşlenmez.</summary>
public sealed class Hold
{
    public Guid Id { get; set; }

    public Guid ItemId { get; set; }

    public string CustomerId { get; set; } = string.Empty;

    public DateTimeOffset StartAt { get; set; }

    public DateTimeOffset EndAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public HoldStatus Status { get; set; }

    public string IdempotencyKey { get; set; } = string.Empty;

    public string? BookingId { get; set; }

    public Guid? ReservationId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
