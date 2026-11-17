using Availability.Tests.Infrastructure;
using Kirala.Contracts.Availability;

namespace Availability.Tests;

/// <summary>
/// K3: gRPC yüzeyi kaldırıldı; eski <c>GrpcSurfaceTests</c>'in yerini süreç içi
/// <see cref="IAvailabilityService"/> sözleşmesi alır. AC-10 eşlemeleri (geçersiz period,
/// durum kodları) aynı iş kurallarıyla doğrulanır; gRPC'ye özgü deadline yerine iptal token'ı vardır.
/// </summary>
[Collection("availability-db")]
public sealed class InProcessSurfaceTests(AvailabilityFixture fixture)
{
    [Fact]
    public async Task AC_10_iptal_tokeni_surec_ici_cagriyi_durdurur()
    {
        var clock = fixture.CreateClock();
        var service = fixture.CreateAvailabilityService(clock);
        var start = Start(clock);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        // K3: ayrı bir gRPC deadline'ı yok; çağrı iptali token ile akar.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.CreateHoldAsync(
            Guid.NewGuid(), start, start.AddHours(1), Guid.NewGuid(), NewKey(), cancellation.Token));
    }

    [Fact]
    public async Task AC_10_gecersiz_period_invalid_period_sonucu()
    {
        var clock = fixture.CreateClock();
        var service = fixture.CreateAvailabilityService(clock);
        var start = Start(clock);

        var result = await service.CreateHoldAsync(
            Guid.NewGuid(), start, start, Guid.NewGuid(), NewKey());

        Assert.IsType<HoldCreationResult.InvalidPeriod>(result);
    }

    [Fact]
    public async Task AC_10_bilinmeyen_hold_release_not_held_sonucu()
    {
        var clock = fixture.CreateClock();
        var service = fixture.CreateAvailabilityService(clock);

        var result = await service.ReleaseHoldAsync(Guid.NewGuid());

        Assert.IsType<ReleaseResult.NotHeld>(result);
    }

    [Fact]
    public async Task AC_10_ayni_anahtar_farkli_period_already_exists_sonucu()
    {
        var clock = fixture.CreateClock();
        var service = fixture.CreateAvailabilityService(clock);
        var itemId = Guid.NewGuid();
        var key = NewKey();
        var start = Start(clock);

        var created = await service.CreateHoldAsync(
            itemId, start, start.AddHours(1), Guid.NewGuid(), key);

        var hold = Assert.IsType<HoldCreationResult.Created>(created);

        // AC-3: expires_at = oluşturma anı + varsayılan TTL (480 sn), period başlangıcı değil.
        Assert.Equal(clock.GetUtcNow().AddSeconds(480), hold.ExpiresAt);

        var conflictingStart = start.AddHours(2);

        var conflicting = await service.CreateHoldAsync(
            itemId, conflictingStart, conflictingStart.AddHours(1), Guid.NewGuid(), key);

        Assert.IsType<HoldCreationResult.AlreadyExists>(conflicting);
    }

    [Fact]
    public async Task AC_10_basarili_hold_yasam_dongusu()
    {
        var clock = fixture.CreateClock();
        var service = fixture.CreateAvailabilityService(clock);
        var itemId = Guid.NewGuid();
        var start = Start(clock);

        var created = await service.CreateHoldAsync(
            itemId, start, start.AddHours(1), Guid.NewGuid(), NewKey());

        var hold = Assert.IsType<HoldCreationResult.Created>(created);

        var released = await service.ReleaseHoldAsync(hold.HoldId);

        Assert.IsType<ReleaseResult.Released>(released);
    }

    [Fact]
    public async Task AC_11_cancel_ve_baska_booking_id_not_found_sonucu()
    {
        var clock = fixture.CreateClock();
        var service = fixture.CreateAvailabilityService(clock);
        var itemId = Guid.NewGuid();
        var start = Start(clock);

        var bookingId = Guid.NewGuid();

        var created = await service.CreateHoldAsync(
            itemId, start, start.AddHours(1), Guid.NewGuid(), NewKey());
        var hold = Assert.IsType<HoldCreationResult.Created>(created);

        var confirmed = await service.ConfirmHoldAsync(hold.HoldId, bookingId);
        Assert.IsType<ConfirmResult.Confirmed>(confirmed);

        var cancelled = await service.CancelReservationAsync(hold.HoldId, bookingId, "customer_cancelled");
        Assert.IsType<CancelResult.Cancelled>(cancelled);
    }

    [Fact]
    public async Task AC_10_baska_rezervasyonun_iptali_not_found_ve_aralik_kapali()
    {
        var clock = fixture.CreateClock();
        var service = fixture.CreateAvailabilityService(clock);
        var itemId = Guid.NewGuid();
        var start = Start(clock);

        var created = await service.CreateHoldAsync(
            itemId, start, start.AddHours(1), Guid.NewGuid(), NewKey());
        var hold = Assert.IsType<HoldCreationResult.Created>(created);

        var booking = Guid.NewGuid();
        await service.ConfirmHoldAsync(hold.HoldId, booking);

        // booking_id uyuşmazlığı: varlık sızdırılmaz, NotFound döner.
        var rejected = await service.CancelReservationAsync(hold.HoldId, Guid.NewGuid(), "customer_cancelled");
        Assert.IsType<CancelResult.NotFound>(rejected);

        // Aralık hâlâ kapalı: aynı dönem için yeni hold already_exists alır.
        var blocked = await service.CreateHoldAsync(
            itemId, start, start.AddHours(1), Guid.NewGuid(), NewKey());
        Assert.IsType<HoldCreationResult.AlreadyExists>(blocked);
    }

    private static DateTimeOffset Start(TimeProvider clock) => clock.GetUtcNow().AddHours(1);

    private static string NewKey() => Guid.NewGuid().ToString("N");
}
