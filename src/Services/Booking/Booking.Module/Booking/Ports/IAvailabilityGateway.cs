namespace Booking.Api.Booking.Ports;

/// <summary>CreateHold sonucu (availability.proto + D-P3-4).</summary>
public abstract record HoldOutcome
{
    public sealed record Created(Guid HoldId, DateTimeOffset ExpiresAt) : HoldOutcome;

    public sealed record AlreadyExists : HoldOutcome;

    public sealed record InvalidPeriod : HoldOutcome;

    public sealed record Unavailable : HoldOutcome;
}

/// <summary>ReleaseHold sonucu; idempotent, ikinci çağrı <c>NotHeld</c> döner.</summary>
public abstract record ReleaseOutcome
{
    public sealed record Released : ReleaseOutcome;

    public sealed record NotHeld : ReleaseOutcome;

    public sealed record Unavailable : ReleaseOutcome;
}

/// <summary>
/// CancelReservation sonucu (D-P3-13): onaylı rezervasyonu iptal eden tek yol.
/// <c>NotFound</c> yan etki değildir (zaten iptal/başka booking); <c>Unavailable</c> telafi hatasıdır.
/// </summary>
public abstract record CancelOutcome
{
    public sealed record Cancelled : CancelOutcome;

    public sealed record NotFound : CancelOutcome;

    public sealed record Unavailable : CancelOutcome;
}

/// <summary>ConfirmHold sonucu; TTL dolmuş hold <c>HoldNotFound</c> (AC-6/7 matrisi).</summary>
public abstract record ConfirmOutcome
{
    public sealed record Confirmed(Guid ReservationId) : ConfirmOutcome;

    public sealed record HoldNotFound : ConfirmOutcome;

    public sealed record Unavailable : ConfirmOutcome;
}

public interface IAvailabilityGateway
{
    Task<HoldOutcome> CreateHoldAsync(
        Guid itemId,
        DateTimeOffset start,
        DateTimeOffset end,
        Guid customerId,
        string idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<ReleaseOutcome> ReleaseHoldAsync(Guid holdId, CancellationToken cancellationToken = default);

    Task<ConfirmOutcome> ConfirmHoldAsync(
        Guid holdId,
        Guid bookingId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Onaylı rezervasyonu (veya held kaydı) iptal eder; envanteri açan tek yol budur.
    /// <c>bookingId</c> uyuşmazsa <c>NotFound</c> döner ve aralık kapalı kalır.
    /// </summary>
    Task<CancelOutcome> CancelReservationAsync(
        Guid holdId,
        Guid bookingId,
        string reason,
        CancellationToken cancellationToken = default);
}
