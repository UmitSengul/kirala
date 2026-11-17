using Availability.Tests.Infrastructure;
using Kirala.Contracts.Availability;

namespace Availability.Tests;

/// <summary>
/// K3: <c>AvailabilityServiceAdapter</c>'ın iş kuralları üzerindeki sözleşme davranışı:
/// idempotency (confirm/cancel) ve expire-on-read eşlemesi.
/// </summary>
[Collection("availability-db")]
public sealed class InProcessAvailabilityTests(AvailabilityFixture fixture)
{
    [Fact]
    public async Task K3_ayni_booking_ile_ikinci_confirm_ayni_rezervasyonu_doner()
    {
        var clock = fixture.CreateClock();
        var service = fixture.CreateAvailabilityService(clock);
        var itemId = Guid.NewGuid();
        var start = Start(clock);
        var bookingId = Guid.NewGuid();

        var created = await service.CreateHoldAsync(
            itemId, start, start.AddHours(1), Guid.NewGuid(), NewKey());
        var hold = Assert.IsType<HoldCreationResult.Created>(created);

        var first = Assert.IsType<ConfirmResult.Confirmed>(
            await service.ConfirmHoldAsync(hold.HoldId, bookingId));
        var second = Assert.IsType<ConfirmResult.Confirmed>(
            await service.ConfirmHoldAsync(hold.HoldId, bookingId));

        Assert.Equal(first.ReservationId, second.ReservationId);
    }

    [Fact]
    public async Task K3_ikinci_cancel_idempotent_cancelled_doner()
    {
        var clock = fixture.CreateClock();
        var service = fixture.CreateAvailabilityService(clock);
        var start = Start(clock);
        var bookingId = Guid.NewGuid();

        var created = await service.CreateHoldAsync(
            Guid.NewGuid(), start, start.AddHours(1), Guid.NewGuid(), NewKey());
        var hold = Assert.IsType<HoldCreationResult.Created>(created);

        await service.ConfirmHoldAsync(hold.HoldId, bookingId);

        Assert.IsType<CancelResult.Cancelled>(
            await service.CancelReservationAsync(hold.HoldId, bookingId, "customer_cancelled"));
        Assert.IsType<CancelResult.Cancelled>(
            await service.CancelReservationAsync(hold.HoldId, bookingId, "customer_cancelled"));
    }

    [Fact]
    public async Task K3_suresi_dolmus_hold_confirm_hold_not_found_doner()
    {
        var clock = fixture.CreateClock();
        var service = fixture.CreateAvailabilityService(clock);
        var start = Start(clock);

        var created = await service.CreateHoldAsync(
            Guid.NewGuid(), start, start.AddHours(1), Guid.NewGuid(), NewKey());
        var hold = Assert.IsType<HoldCreationResult.Created>(created);

        // TTL 480 sn; 10 dk sonra hold süresi dolmuş olur (expire-on-read).
        clock.Advance(TimeSpan.FromMinutes(10));

        Assert.IsType<ConfirmResult.HoldNotFound>(
            await service.ConfirmHoldAsync(hold.HoldId, Guid.NewGuid()));
    }

    [Fact]
    public async Task K3_baska_booking_ile_confirm_unavailable_doner()
    {
        var clock = fixture.CreateClock();
        var service = fixture.CreateAvailabilityService(clock);
        var start = Start(clock);

        var created = await service.CreateHoldAsync(
            Guid.NewGuid(), start, start.AddHours(1), Guid.NewGuid(), NewKey());
        var hold = Assert.IsType<HoldCreationResult.Created>(created);

        await service.ConfirmHoldAsync(hold.HoldId, Guid.NewGuid());

        // Eski gRPC eşlemesi: already_exists → Internal → Booking Unavailable.
        Assert.IsType<ConfirmResult.Unavailable>(
            await service.ConfirmHoldAsync(hold.HoldId, Guid.NewGuid()));
    }

    private static DateTimeOffset Start(TimeProvider clock) => clock.GetUtcNow().AddHours(1);

    private static string NewKey() => Guid.NewGuid().ToString("N");
}
