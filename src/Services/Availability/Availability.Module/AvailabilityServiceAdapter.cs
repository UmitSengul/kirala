using Availability.Api.Availability;
using Kirala.Contracts.Availability;

namespace Availability.Api;

/// <summary>
/// K3: <see cref="IAvailabilityService"/>'in gerçek implementasyonu; iş kuralı <see cref="HoldService"/>
/// içinde kalır. Bu adaptör yalnız <see cref="Result{T}"/> hata kodlarını taşıma-nötr sözleşme
/// sonuçlarına çevirir; eşleme **eski gRPC eşlemesiyle birebir** aynıdır:
/// <list type="bullet">
/// <item>already_exists → AlreadyExists</item>
/// <item>invalid_period/invalid_ttl/invalid_idempotency_key → InvalidPeriod</item>
/// <item>item_not_found / diğer → Unavailable (Booking'in mevcut CreateHold davranışı)</item>
/// <item>hold_not_found → HoldNotFound (Confirm), NotHeld (Release), NotFound (Cancel)</item>
/// <item>confirm'te already_exists → Unavailable (eski Internal eşlemesi)</item>
/// </list>
/// </summary>
public sealed class AvailabilityServiceAdapter(HoldService holds) : IAvailabilityService
{
    public async Task<HoldCreationResult> CreateHoldAsync(
        Guid itemId,
        DateTimeOffset start,
        DateTimeOffset end,
        Guid customerId,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        var result = await holds.CreateHoldAsync(
            itemId.ToString(),
            new Period(start, end),
            customerId.ToString(),
            // 0 = "gönderilmedi": eski gRPC istemcisinin davranışı (varsayılan TTL).
            ttlSeconds: 0,
            idempotencyKey,
            cancellationToken);

        if (result.IsSuccess)
        {
            var hold = result.Value!;

            return new HoldCreationResult.Created(hold.Id, hold.ExpiresAt);
        }

        return result.Error switch
        {
            "already_exists" => new HoldCreationResult.AlreadyExists(),
            "invalid_period" or "invalid_ttl" or "invalid_idempotency_key" =>
                new HoldCreationResult.InvalidPeriod(),
            _ => new HoldCreationResult.Unavailable(),
        };
    }

    public async Task<ReleaseResult> ReleaseHoldAsync(
        Guid holdId,
        CancellationToken cancellationToken = default)
    {
        var result = await holds.ReleaseHoldAsync(holdId.ToString(), cancellationToken);

        if (result.IsSuccess)
        {
            return result.Value
                ? new ReleaseResult.Released()
                : new ReleaseResult.NotHeld();
        }

        // Eski NotFound → NotHeld; diğer hatalar (Internal) → Unavailable.
        return result.Error is "hold_not_found"
            ? new ReleaseResult.NotHeld()
            : new ReleaseResult.Unavailable();
    }

    public async Task<ConfirmResult> ConfirmHoldAsync(
        Guid holdId,
        Guid bookingId,
        CancellationToken cancellationToken = default)
    {
        var result = await holds.ConfirmHoldAsync(
            holdId.ToString(),
            bookingId.ToString(),
            cancellationToken);

        if (result.IsSuccess)
        {
            return new ConfirmResult.Confirmed(result.Value);
        }

        return result.Error switch
        {
            "hold_not_found" => new ConfirmResult.HoldNotFound(),
            // Eski gRPC eşlemesi: already_exists → Internal → Booking Unavailable.
            _ => new ConfirmResult.Unavailable(),
        };
    }

    public async Task<CancelResult> CancelReservationAsync(
        Guid holdId,
        Guid bookingId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        var result = await holds.CancelReservationAsync(
            holdId.ToString(),
            bookingId.ToString(),
            reason,
            cancellationToken);

        if (result.IsSuccess)
        {
            return result.Value
                ? new CancelResult.Cancelled()
                : new CancelResult.NotFound();
        }

        // Eski NotFound → NotFound; diğer hatalar → Unavailable.
        return result.Error is "hold_not_found"
            ? new CancelResult.NotFound()
            : new CancelResult.Unavailable();
    }
}
