using Booking.Api.Booking.Ports;
using Kirala.Contracts.Availability;
using Microsoft.Extensions.DependencyInjection;

namespace Booking.Api.Booking.Clients;

/// <summary>
/// K3: Availability süreç içi. Singleton'dır ve her çağrıda kendi DI scope'unu açar: gRPC'nin
/// "çağrı başına DbContext" semantiği korunur, <see cref="Reaper.PendingBookingReaper"/> gibi
/// singleton tüketiciler scoped servislere bağlanmaz.
/// <para>
/// Hata eşlemesi eski <c>AvailabilityGrpcGateway</c> ile birebir aynıdır; beklenmeyen istisna
/// (DB erişilemez vb.) <see cref="HoldOutcome.Unavailable"/>'a düşer — gRPC'nin
/// <c>Internal</c>/ağ hatası eşlemesinin karşılığı.
/// </para>
/// </summary>
public sealed class InProcessAvailabilityGateway(
    IServiceScopeFactory scopeFactory,
    ILogger<InProcessAvailabilityGateway> logger) : IAvailabilityGateway
{
    public Task<HoldOutcome> CreateHoldAsync(
        Guid itemId,
        DateTimeOffset start,
        DateTimeOffset end,
        Guid customerId,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
        => ExecuteAsync(
            "CreateHold",
            async service => Map(await service.CreateHoldAsync(
                itemId,
                start,
                end,
                customerId,
                idempotencyKey,
                cancellationToken)),
            new HoldOutcome.Unavailable(),
            cancellationToken);

    public Task<ReleaseOutcome> ReleaseHoldAsync(
        Guid holdId,
        CancellationToken cancellationToken = default)
        => ExecuteAsync(
            "ReleaseHold",
            async service => Map(await service.ReleaseHoldAsync(holdId, cancellationToken)),
            new ReleaseOutcome.Unavailable(),
            cancellationToken);

    public Task<ConfirmOutcome> ConfirmHoldAsync(
        Guid holdId,
        Guid bookingId,
        CancellationToken cancellationToken = default)
        => ExecuteAsync(
            "ConfirmHold",
            async service => Map(await service.ConfirmHoldAsync(holdId, bookingId, cancellationToken)),
            new ConfirmOutcome.Unavailable(),
            cancellationToken);

    public Task<CancelOutcome> CancelReservationAsync(
        Guid holdId,
        Guid bookingId,
        string reason,
        CancellationToken cancellationToken = default)
        => ExecuteAsync(
            "CancelReservation",
            async service => Map(await service.CancelReservationAsync(
                holdId,
                bookingId,
                reason,
                cancellationToken)),
            new CancelOutcome.Unavailable(),
            cancellationToken);

    private async Task<T> ExecuteAsync<T>(
        string call,
        Func<IAvailabilityService, Task<T>> action,
        T unavailable,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<IAvailabilityService>();

            return await action(service);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "availability.surec_ici_cagri_basarisiz call={Call}", call);
            return unavailable;
        }
    }

    private static HoldOutcome Map(HoldCreationResult result) => result switch
    {
        HoldCreationResult.Created created => new HoldOutcome.Created(created.HoldId, created.ExpiresAt),
        HoldCreationResult.AlreadyExists => new HoldOutcome.AlreadyExists(),
        HoldCreationResult.InvalidPeriod => new HoldOutcome.InvalidPeriod(),
        _ => new HoldOutcome.Unavailable(),
    };

    private static ReleaseOutcome Map(ReleaseResult result) => result switch
    {
        ReleaseResult.Released => new ReleaseOutcome.Released(),
        ReleaseResult.NotHeld => new ReleaseOutcome.NotHeld(),
        _ => new ReleaseOutcome.Unavailable(),
    };

    private static ConfirmOutcome Map(ConfirmResult result) => result switch
    {
        ConfirmResult.Confirmed confirmed => new ConfirmOutcome.Confirmed(confirmed.ReservationId),
        ConfirmResult.HoldNotFound => new ConfirmOutcome.HoldNotFound(),
        _ => new ConfirmOutcome.Unavailable(),
    };

    private static CancelOutcome Map(CancelResult result) => result switch
    {
        CancelResult.Cancelled => new CancelOutcome.Cancelled(),
        CancelResult.NotFound => new CancelOutcome.NotFound(),
        _ => new CancelOutcome.Unavailable(),
    };
}
