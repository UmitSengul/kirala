using Availability.Api.Availability;
using Availability.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Availability.Tests;

/// <summary>AC-3, AC-5, AC-6, AC-7 + D-P2-7 idempotency.</summary>
[Collection("availability-db")]
public class HoldLifecycleTests(AvailabilityFixture fixture)
{
    [Fact]
    public async Task AC_3_hold_olusturur_ve_expires_at_now_arti_varsayilan_ttl()
    {
        var time = fixture.CreateClock();
        await using var db = fixture.CreateDbContext();
        var service = new HoldService(db, time);
        var itemId = Guid.NewGuid().ToString();
        var start = AvailabilityFixture.Now;

        var result = await service.CreateHoldAsync(
            itemId,
            new Period(start, start.AddHours(2)),
            "customer-1",
            0,
            NewKey());

        Assert.True(result.IsSuccess);

        var hold = result.Value!;
        Assert.NotEqual(Guid.Empty, hold.Id);
        Assert.Equal(start, hold.StartAt);
        Assert.Equal(start.AddHours(2), hold.EndAt);
        Assert.Equal(start.AddSeconds(HoldService.DefaultTtlSeconds), hold.ExpiresAt);
        Assert.Equal(start, hold.CreatedAt);
        Assert.Equal(HoldStatus.Held, hold.Status);

        var stored = await db.Holds.AsNoTracking().SingleAsync(candidate => candidate.Id == hold.Id);
        Assert.Equal(HoldStatus.Held, stored.Status);
        Assert.Equal(start.AddMinutes(8), stored.ExpiresAt);
    }

    [Fact]
    public async Task AC_3_ozel_ttl_ile_hold_olusturur()
    {
        var time = fixture.CreateClock();
        await using var db = fixture.CreateDbContext();
        var service = new HoldService(db, time);
        var start = AvailabilityFixture.Now;

        var result = await service.CreateHoldAsync(
            Guid.NewGuid().ToString(),
            new Period(start, start.AddHours(1)),
            "customer-1",
            60,
            NewKey());

        Assert.True(result.IsSuccess);
        Assert.Equal(start.AddSeconds(60), result.Value!.ExpiresAt);
    }

    [Fact]
    public async Task AC_5_ttl_dolunca_envanter_serbest_kalir()
    {
        var time = fixture.CreateClock();
        await using var db = fixture.CreateDbContext();
        var service = new HoldService(db, time);
        var itemId = Guid.NewGuid().ToString();
        var start = AvailabilityFixture.Now;
        var period = new Period(start, start.AddHours(1));

        var created = await service.CreateHoldAsync(
            itemId,
            period,
            "customer-1",
            60,
            NewKey());

        Assert.True(created.IsSuccess);

        var blocked = await service.CheckAvailabilityAsync(itemId, period);
        Assert.False(blocked.Value.Available);

        time.SetUtcNow(created.Value!.ExpiresAt.AddSeconds(1));

        var freed = await service.CheckAvailabilityAsync(itemId, period);
        Assert.True(freed.IsSuccess);
        Assert.True(freed.Value.Available);

        var storedStatus = await db.Holds
            .AsNoTracking()
            .Where(hold => hold.Id == created.Value.Id)
            .Select(hold => hold.Status)
            .SingleAsync();

        Assert.Equal(HoldStatus.Expired, storedStatus);
    }

    [Fact]
    public async Task AC_6_release_iki_kez_cagrilinca_ikinci_kez_yan_etki_yok()
    {
        var time = fixture.CreateClock();
        await using var db = fixture.CreateDbContext();
        var service = new HoldService(db, time);
        var itemId = Guid.NewGuid().ToString();
        var start = AvailabilityFixture.Now;
        var period = new Period(start, start.AddHours(1));

        var created = await service.CreateHoldAsync(
            itemId,
            period,
            "customer-1",
            HoldService.DefaultTtlSeconds,
            NewKey());

        Assert.True(created.IsSuccess);
        var holdId = created.Value!.Id.ToString();

        var first = await service.ReleaseHoldAsync(holdId);
        var second = await service.ReleaseHoldAsync(holdId);

        Assert.True(first.IsSuccess);
        Assert.True(first.Value);
        Assert.True(second.IsSuccess);
        Assert.False(second.Value);

        var storedStatus = await db.Holds
            .AsNoTracking()
            .Where(hold => hold.Id == created.Value.Id)
            .Select(hold => hold.Status)
            .SingleAsync();

        Assert.Equal(HoldStatus.Released, storedStatus);

        // Serbest kalan aralık yeniden müsait ve yeni hold alabilir.
        var available = await service.CheckAvailabilityAsync(itemId, period);
        Assert.True(available.Value.Available);

        var rehold = await service.CreateHoldAsync(
            itemId,
            period,
            "customer-2",
            HoldService.DefaultTtlSeconds,
            NewKey());

        Assert.True(rehold.IsSuccess);
    }

    [Fact]
    public async Task AC_7_confirm_sonrasi_aralik_baska_holde_kapali()
    {
        var time = fixture.CreateClock();
        await using var db = fixture.CreateDbContext();
        var service = new HoldService(db, time);
        var itemId = Guid.NewGuid().ToString();
        var start = AvailabilityFixture.Now;
        var period = new Period(start, start.AddHours(2));

        var created = await service.CreateHoldAsync(
            itemId,
            period,
            "customer-1",
            HoldService.DefaultTtlSeconds,
            NewKey());

        Assert.True(created.IsSuccess);

        var confirmed = await service.ConfirmHoldAsync(created.Value!.Id.ToString(), "booking-1");
        Assert.True(confirmed.IsSuccess);
        Assert.NotEqual(Guid.Empty, confirmed.Value);

        var blocked = await service.CreateHoldAsync(
            itemId,
            period,
            "customer-2",
            HoldService.DefaultTtlSeconds,
            NewKey());

        Assert.False(blocked.IsSuccess);
        Assert.Equal("already_exists", blocked.Error);

        var availability = await service.CheckAvailabilityAsync(itemId, period);
        Assert.False(availability.Value.Available);
        Assert.Equal("booked", availability.Value.ConflictReason);

        // D-P2-8: aynı booking_id ile tekrar confirm aynı reservation_id'yi döner.
        var repeated = await service.ConfirmHoldAsync(created.Value.Id.ToString(), "booking-1");
        Assert.True(repeated.IsSuccess);
        Assert.Equal(confirmed.Value, repeated.Value);

        var differentBooking = await service.ConfirmHoldAsync(created.Value.Id.ToString(), "booking-2");
        Assert.False(differentBooking.IsSuccess);
        Assert.Equal("already_exists", differentBooking.Error);
    }

    [Fact]
    public async Task D_P2_7_ayni_anahtar_ayni_period_mevcut_hold_u_dondurur()
    {
        var time = fixture.CreateClock();
        await using var db = fixture.CreateDbContext();
        var service = new HoldService(db, time);
        var itemId = Guid.NewGuid().ToString();
        var start = AvailabilityFixture.Now;
        var period = new Period(start, start.AddHours(1));
        var key = NewKey();

        var first = await service.CreateHoldAsync(itemId, period, "customer-1", 480, key);
        var second = await service.CreateHoldAsync(itemId, period, "customer-1", 480, key);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal(first.Value!.Id, second.Value!.Id);

        var count = await db.Holds
            .AsNoTracking()
            .CountAsync(hold => hold.ItemId == Guid.Parse(itemId) && hold.IdempotencyKey == key);

        Assert.Equal(1, count);
    }

    [Fact]
    public async Task D_P2_7_ayni_anahtar_farkli_period_already_exists_doner()
    {
        var time = fixture.CreateClock();
        await using var db = fixture.CreateDbContext();
        var service = new HoldService(db, time);
        var itemId = Guid.NewGuid().ToString();
        var start = AvailabilityFixture.Now;
        var key = NewKey();

        var first = await service.CreateHoldAsync(
            itemId,
            new Period(start, start.AddHours(1)),
            "customer-1",
            480,
            key);

        Assert.True(first.IsSuccess);

        var second = await service.CreateHoldAsync(
            itemId,
            new Period(start.AddHours(2), start.AddHours(3)),
            "customer-1",
            480,
            key);

        Assert.False(second.IsSuccess);
        Assert.Equal("already_exists", second.Error);
    }

    [Fact]
    public async Task D_P2_7_suresi_dolmus_hold_yeni_hold_uretir()
    {
        var time = fixture.CreateClock();
        await using var db = fixture.CreateDbContext();
        var service = new HoldService(db, time);
        var itemId = Guid.NewGuid().ToString();
        var start = AvailabilityFixture.Now;
        var period = new Period(start, start.AddHours(1));
        var key = NewKey();

        var first = await service.CreateHoldAsync(itemId, period, "customer-1", 60, key);
        Assert.True(first.IsSuccess);

        time.SetUtcNow(first.Value!.ExpiresAt.AddSeconds(1));

        var second = await service.CreateHoldAsync(itemId, period, "customer-1", 60, key);

        Assert.True(second.IsSuccess);
        Assert.NotEqual(first.Value.Id, second.Value!.Id);

        var statuses = await db.Holds
            .AsNoTracking()
            .Where(hold => hold.ItemId == Guid.Parse(itemId) && hold.IdempotencyKey == key)
            .Select(hold => hold.Status)
            .ToListAsync();

        Assert.Equal(2, statuses.Count);
        Assert.Equal(1, statuses.Count(status => status == HoldStatus.Expired));
        Assert.Equal(1, statuses.Count(status => status == HoldStatus.Held));
    }

    [Fact]
    public async Task D_P2_7_birakilan_hold_yeni_hold_uretir()
    {
        var time = fixture.CreateClock();
        await using var db = fixture.CreateDbContext();
        var service = new HoldService(db, time);
        var itemId = Guid.NewGuid().ToString();
        var start = AvailabilityFixture.Now;
        var period = new Period(start, start.AddHours(1));
        var key = NewKey();

        var first = await service.CreateHoldAsync(itemId, period, "customer-1", 480, key);
        Assert.True(first.IsSuccess);

        var released = await service.ReleaseHoldAsync(first.Value!.Id.ToString());
        Assert.True(released.IsSuccess);
        Assert.True(released.Value);

        var second = await service.CreateHoldAsync(itemId, period, "customer-1", 480, key);

        Assert.True(second.IsSuccess);
        Assert.NotEqual(first.Value.Id, second.Value!.Id);

        var statuses = await db.Holds
            .AsNoTracking()
            .Where(hold => hold.ItemId == Guid.Parse(itemId) && hold.IdempotencyKey == key)
            .Select(hold => hold.Status)
            .ToListAsync();

        Assert.Equal(2, statuses.Count);
        Assert.Equal(1, statuses.Count(status => status == HoldStatus.Released));
        Assert.Equal(1, statuses.Count(status => status == HoldStatus.Held));
    }

    private static string NewKey() => Guid.NewGuid().ToString("N");
}
