using Kirala.Contracts.Availability;

namespace Booking.Tests.Infrastructure;

/// <summary>
/// K3 testleri için : gerçek Catalog TestServer'ı + süreç içi Availability'nin geçici veritabanı.
/// (Availability "host"u kalmadı; Booking host'u kendi içinde <c>AvailabilityServiceAdapter</c>'ı çalıştırır.)
/// </summary>
public sealed class CatalogAvailabilityHosts : IAsyncLifetime
{
    public CatalogTestHost Catalog { get; private set; } = null!;

    public AvailabilityTestDatabase Availability { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        Catalog = await CatalogTestHost.StartAsync();
        Availability = await AvailabilityTestDatabase.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await Availability.DisposeAsync();
        await Catalog.DisposeAsync();
    }
}

/// <summary>
/// <see cref="IAvailabilityService"/> test çifti: sonuç/istisna enjekte edilebilir.
/// </summary>
public sealed class FakeAvailabilityService : IAvailabilityService
{
    public Func<Task<HoldCreationResult>>? CreateHold { get; set; }

    public Func<Task<ReleaseResult>>? ReleaseHold { get; set; }

    public Func<Task<ConfirmResult>>? ConfirmHold { get; set; }

    public Func<Task<CancelResult>>? CancelReservation { get; set; }

    public Task<HoldCreationResult> CreateHoldAsync(
        Guid itemId,
        DateTimeOffset start,
        DateTimeOffset end,
        Guid customerId,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
        => CreateHold?.Invoke() ?? Task.FromResult<HoldCreationResult>(new HoldCreationResult.Unavailable());

    public Task<ReleaseResult> ReleaseHoldAsync(Guid holdId, CancellationToken cancellationToken = default)
        => ReleaseHold?.Invoke() ?? Task.FromResult<ReleaseResult>(new ReleaseResult.Unavailable());

    public Task<ConfirmResult> ConfirmHoldAsync(
        Guid holdId,
        Guid bookingId,
        CancellationToken cancellationToken = default)
        => ConfirmHold?.Invoke() ?? Task.FromResult<ConfirmResult>(new ConfirmResult.Unavailable());

    public Task<CancelResult> CancelReservationAsync(
        Guid holdId,
        Guid bookingId,
        string reason,
        CancellationToken cancellationToken = default)
        => CancelReservation?.Invoke() ?? Task.FromResult<CancelResult>(new CancelResult.Unavailable());
}
