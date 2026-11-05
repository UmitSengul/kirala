using Availability.Api.Availability;
using Availability.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Availability.Tests;

/// <summary>
/// AC-11: <c>CancelReservation</c> onaylı rezervasyonu iptal eder ve aralığı açar; başka
/// <c>booking_id</c> reddedilir, ikinci iptal idempotenttir, <c>held</c> kayıt da iptal edilebilir (D-P3-13).
/// </summary>
[Collection("availability-db")]
public class CancellationTests(AvailabilityFixture fixture)
{
    [Fact]
    public async Task AC_11_onayli_rezervasyon_iptal_edilince_aralik_acilir()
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

        var blocked = await service.CheckAvailabilityAsync(itemId, period);
        Assert.True(blocked.IsSuccess);
        Assert.False(blocked.Value.Available);
        Assert.Equal("booked", blocked.Value.ConflictReason);

        var cancelled = await service.CancelReservationAsync(
            created.Value.Id.ToString(),
            "booking-1",
            "customer_cancelled");

        Assert.True(cancelled.IsSuccess);
        Assert.True(cancelled.Value);

        var freed = await service.CheckAvailabilityAsync(itemId, period);
        Assert.True(freed.IsSuccess);
        Assert.True(freed.Value.Available);
        Assert.Null(freed.Value.ConflictReason);

        var stored = await db.Holds
            .AsNoTracking()
            .SingleAsync(hold => hold.Id == created.Value.Id);

        Assert.Equal(HoldStatus.Cancelled, stored.Status);

        // EXCLUDE kısıtı yalnız held|confirmed satırları görür: cancelled aralık yeni hold alabilir.
        var rehold = await service.CreateHoldAsync(
            itemId,
            period,
            "customer-2",
            HoldService.DefaultTtlSeconds,
            NewKey());

        Assert.True(rehold.IsSuccess);
        Assert.NotEqual(created.Value.Id, rehold.Value!.Id);
    }

    [Fact]
    public async Task AC_11_baska_booking_id_ile_iptal_reddedilir()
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

        var rejected = await service.CancelReservationAsync(
            created.Value.Id.ToString(),
            "booking-2",
            "customer_cancelled");

        Assert.False(rejected.IsSuccess);
        Assert.Equal("hold_not_found", rejected.Error);

        // Varlık sızdırılmaz: kayıt confirmed kalır ve aralık kapalıdır.
        var stored = await db.Holds
            .AsNoTracking()
            .SingleAsync(hold => hold.Id == created.Value.Id);

        Assert.Equal(HoldStatus.Confirmed, stored.Status);

        var blocked = await service.CheckAvailabilityAsync(itemId, period);
        Assert.True(blocked.IsSuccess);
        Assert.False(blocked.Value.Available);
        Assert.Equal("booked", blocked.Value.ConflictReason);

        var conflicting = await service.CreateHoldAsync(
            itemId,
            period,
            "customer-2",
            HoldService.DefaultTtlSeconds,
            NewKey());

        Assert.False(conflicting.IsSuccess);
        Assert.Equal("already_exists", conflicting.Error);
    }

    [Fact]
    public async Task AC_11_ikinci_iptal_idempotent()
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

        var confirmed = await service.ConfirmHoldAsync(created.Value!.Id.ToString(), "booking-1");
        Assert.True(confirmed.IsSuccess);

        var holdId = created.Value.Id.ToString();
        var first = await service.CancelReservationAsync(holdId, "booking-1", "customer_cancelled");
        var second = await service.CancelReservationAsync(holdId, "booking-1", "customer_cancelled");

        Assert.True(first.IsSuccess);
        Assert.True(first.Value);
        Assert.True(second.IsSuccess);
        Assert.True(second.Value);

        var stored = await db.Holds
            .AsNoTracking()
            .SingleAsync(hold => hold.Id == created.Value.Id);

        Assert.Equal(HoldStatus.Cancelled, stored.Status);

        // Yan etki yok: yeni satır üretilmez, aralık açık kalır.
        var total = await db.Holds
            .AsNoTracking()
            .CountAsync(hold => hold.ItemId == Guid.Parse(itemId));

        Assert.Equal(1, total);

        var available = await service.CheckAvailabilityAsync(itemId, period);
        Assert.True(available.Value.Available);
    }

    [Fact]
    public async Task AC_11_confirm_edilmemis_hold_iptal_edilebilir()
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
        Assert.Equal(HoldStatus.Held, created.Value!.Status);

        var cancelled = await service.CancelReservationAsync(
            created.Value.Id.ToString(),
            "booking-1",
            "payment_declined");

        Assert.True(cancelled.IsSuccess);
        Assert.True(cancelled.Value);

        var stored = await db.Holds
            .AsNoTracking()
            .SingleAsync(hold => hold.Id == created.Value.Id);

        Assert.Equal(HoldStatus.Cancelled, stored.Status);

        var available = await service.CheckAvailabilityAsync(itemId, period);
        Assert.True(available.IsSuccess);
        Assert.True(available.Value.Available);

        var rehold = await service.CreateHoldAsync(
            itemId,
            period,
            "customer-2",
            HoldService.DefaultTtlSeconds,
            NewKey());

        Assert.True(rehold.IsSuccess);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1111-2222")]
    [InlineData("00000000-0000-0000-0000-000000000001")]
    public async Task AC_11_bilinmeyen_hold_not_found(string holdId)
    {
        var time = fixture.CreateClock();
        await using var db = fixture.CreateDbContext();
        var service = new HoldService(db, time);

        var result = await service.CancelReservationAsync(holdId, "booking-1", "customer_cancelled");

        Assert.False(result.IsSuccess);
        Assert.Equal("hold_not_found", result.Error);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AC_11_released_ve_expired_kayit_false_doner(bool release)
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

        HoldStatus expectedStatus;

        if (release)
        {
            var released = await service.ReleaseHoldAsync(created.Value!.Id.ToString());
            Assert.True(released.IsSuccess);
            Assert.True(released.Value);
            expectedStatus = HoldStatus.Released;
        }
        else
        {
            // TTL doldu: expire-on-read satırı expired yapar (D-P2-1).
            time.SetUtcNow(created.Value!.ExpiresAt.AddSeconds(1));
            expectedStatus = HoldStatus.Expired;
        }

        var result = await service.CancelReservationAsync(
            created.Value!.Id.ToString(),
            "booking-1",
            "customer_cancelled");

        Assert.True(result.IsSuccess);
        Assert.False(result.Value);

        var stored = await db.Holds
            .AsNoTracking()
            .SingleAsync(hold => hold.Id == created.Value.Id);

        Assert.Equal(expectedStatus, stored.Status);

        // Yan etki yok: aralık zaten açık.
        var available = await service.CheckAvailabilityAsync(itemId, period);
        Assert.True(available.IsSuccess);
        Assert.True(available.Value.Available);
    }

    private static string NewKey() => Guid.NewGuid().ToString("N");
}
