namespace Kirala.Contracts.Availability;

/// <summary>
/// K3: Booking → Availability çağrısının süreç içi sözleşmesi. gRPC yüzeyi kaldırıldı; Booking
/// modülü <see cref="Availability.Api.AvailabilityModule"/>'ü referans etmeden bu arayüzü tüketir
/// (modül sınırı derleme zamanında korunur).
/// <para>
/// Sonuçlar taşıma-nötrdür: eski gRPC durum kodlarının (AlreadyExists/InvalidArgument/NotFound/Internal)
/// Booking port'larına eşlemesi K3'te birebir korunur; eşleme iki adaptörde yapılır (Availability
/// tarafında <c>AvailabilityServiceAdapter</c>, Booking tarafında <c>InProcessAvailabilityGateway</c>).
/// </para>
/// <para>
/// Çağrı başına tek bir <c>HoldService</c>/DbContext scope'u kullanılır (gRPC'nin çağrı başına
/// bağlantı semantiğinin karşılığı). İptal token'ı çağrı boyunca akar; ayrı bir deadline yoktur.
/// </para>
/// </summary>
public interface IAvailabilityService
{
    Task<HoldCreationResult> CreateHoldAsync(
        Guid itemId,
        DateTimeOffset start,
        DateTimeOffset end,
        Guid customerId,
        string idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<ReleaseResult> ReleaseHoldAsync(Guid holdId, CancellationToken cancellationToken = default);

    Task<ConfirmResult> ConfirmHoldAsync(
        Guid holdId,
        Guid bookingId,
        CancellationToken cancellationToken = default);

    Task<CancelResult> CancelReservationAsync(
        Guid holdId,
        Guid bookingId,
        string reason,
        CancellationToken cancellationToken = default);
}

/// <summary>CreateHold sonucu; eski gRPC eşlemesi: already_exists→AlreadyExists, invalid_*→InvalidPeriod,
/// item_not_found/diğer→Unavailable (Booking'in mevcut davranışı).</summary>
public abstract record HoldCreationResult
{
    public sealed record Created(Guid HoldId, DateTimeOffset ExpiresAt) : HoldCreationResult;

    public sealed record AlreadyExists : HoldCreationResult;

    public sealed record InvalidPeriod : HoldCreationResult;

    public sealed record Unavailable : HoldCreationResult;
}

/// <summary>ReleaseHold sonucu; idempotent: ikinci çağrı <see cref="NotHeld"/>.</summary>
public abstract record ReleaseResult
{
    public sealed record Released : ReleaseResult;

    public sealed record NotHeld : ReleaseResult;

    public sealed record Unavailable : ReleaseResult;
}

/// <summary>ConfirmHold sonucu; TTL dolmuş/expired hold <see cref="HoldNotFound"/>.</summary>
public abstract record ConfirmResult
{
    public sealed record Confirmed(Guid ReservationId) : ConfirmResult;

    public sealed record HoldNotFound : ConfirmResult;

    public sealed record Unavailable : ConfirmResult;
}

/// <summary>CancelReservation sonucu; başka booking'e ait/terminal kayıt <see cref="NotFound"/>.</summary>
public abstract record CancelResult
{
    public sealed record Cancelled : CancelResult;

    public sealed record NotFound : CancelResult;

    public sealed record Unavailable : CancelResult;
}
