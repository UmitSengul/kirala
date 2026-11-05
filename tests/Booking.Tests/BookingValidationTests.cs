using Booking.Api.Booking;
using Booking.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Booking.Tests;

/// <summary>AC-13: süre/gün/para sınır matrisi ve geçmiş başlangıç.</summary>
[Collection("booking-db")]
public class BookingValidationTests(BookingFixture fixture)
{
    public static TheoryData<decimal, int, decimal> MoneyCases => new()
    {
        { 0.01m, 1, 0.01m },
        { 9_999_999.99m, 90, 899_999_999.10m },
    };

    [Theory]
    [InlineData(0, 0, false, 0)] // 0 dk
    [InlineData(1, 0, true, 1)] // 1 dk → 1 gün
    [InlineData(24 * 60, 0, true, 1)] // 24 sa → 1 gün
    [InlineData(24 * 60, 1, true, 2)] // 24 sa + 1 sn → 2 gün
    [InlineData(90 * 24 * 60, 0, true, 90)] // 90 gün
    [InlineData(90 * 24 * 60, 1, false, 0)] // 90 gün + 1 sn
    public async Task AC_13_sinirlar(int minutes, int seconds, bool valid, int expectedDays)
    {
        var time = fixture.CreateClock();
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var itemId = catalog.AddItem("DE", 45.00m, "EUR");
        var customerId = Guid.NewGuid();
        var start = BookingFixture.Now.AddHours(1);
        var end = start.AddMinutes(minutes).AddSeconds(seconds);

        await using var db = fixture.CreateDbContext();
        var service = fixture.CreateService(db, time, catalog, availability, payment);

        var result = await service.CreateAsync(
            new CreateBookingRequest(customerId, Guid.NewGuid(), "DE", itemId, start, end));

        if (!valid)
        {
            Assert.False(result.IsSuccess);
            Assert.Equal(BookingErrors.PeriodInvalid, result.Error);
            Assert.Equal(0, await db.Bookings.CountAsync(candidate => candidate.CustomerId == customerId));
            Assert.Equal(0, availability.TotalHoldCount);
            Assert.Equal(0, catalog.Calls);
            return;
        }

        Assert.True(result.IsSuccess);
        Assert.Equal(expectedDays, result.Value!.Booking.Days);
        Assert.Equal(45.00m * expectedDays, result.Value.Booking.TotalAmount);
        Assert.Equal(1, catalog.Calls);
        Assert.Equal(1, availability.TotalHoldCount);

        var stored = await db.Bookings
            .AsNoTracking()
            .SingleAsync(candidate => candidate.Id == result.Value.Booking.Id);

        Assert.Equal(expectedDays, stored.Days);
        Assert.Equal(45.00m * expectedDays, stored.TotalAmount);
    }

    [Fact]
    public async Task AC_13_end_starttan_kucuk_period_invalid()
    {
        var time = fixture.CreateClock();
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var itemId = catalog.AddItem("DE", 45.00m, "EUR");
        var customerId = Guid.NewGuid();
        var start = BookingFixture.Now.AddHours(1);

        await using var db = fixture.CreateDbContext();
        var service = fixture.CreateService(db, time, catalog, availability, payment);

        var result = await service.CreateAsync(new CreateBookingRequest(
            customerId, Guid.NewGuid(), "DE", itemId, start, start.AddMinutes(-1)));

        Assert.False(result.IsSuccess);
        Assert.Equal(BookingErrors.PeriodInvalid, result.Error);
        Assert.Equal(0, await db.Bookings.CountAsync(candidate => candidate.CustomerId == customerId));
        Assert.Equal(0, availability.TotalHoldCount);
    }

    [Fact]
    public async Task AC_13_gecmis_start_period_in_past()
    {
        var time = fixture.CreateClock();
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var itemId = catalog.AddItem("DE", 45.00m, "EUR");
        var customerId = Guid.NewGuid();
        var start = BookingFixture.Now.AddSeconds(-1);

        await using var db = fixture.CreateDbContext();
        var service = fixture.CreateService(db, time, catalog, availability, payment);

        var result = await service.CreateAsync(new CreateBookingRequest(
            customerId, Guid.NewGuid(), "DE", itemId, start, start.AddHours(1)));

        Assert.False(result.IsSuccess);
        Assert.Equal(BookingErrors.PeriodInPast, result.Error);
        Assert.Equal(0, await db.Bookings.CountAsync(candidate => candidate.CustomerId == customerId));
        Assert.Equal(0, availability.TotalHoldCount);
        Assert.Equal(0, catalog.Calls);
    }

    [Fact]
    public async Task AC_13_start_tam_now_gecerli()
    {
        var time = fixture.CreateClock();
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var itemId = catalog.AddItem("DE", 45.00m, "EUR");
        var customerId = Guid.NewGuid();
        var start = BookingFixture.Now;

        await using var db = fixture.CreateDbContext();
        var service = fixture.CreateService(db, time, catalog, availability, payment);

        var result = await service.CreateAsync(new CreateBookingRequest(
            customerId, Guid.NewGuid(), "DE", itemId, start, start.AddHours(1)));

        Assert.True(result.IsSuccess);
        Assert.Equal(1, result.Value!.Booking.Days);
        Assert.Equal(45.00m, result.Value.Booking.TotalAmount);
    }

    [Fact]
    public void AC_13_pricing_gun_sinirlari()
    {
        var start = BookingFixture.Now;

        Assert.Equal(1, Pricing.Days(start, start)); // 0 dk → en az 1
        Assert.Equal(1, Pricing.Days(start, start.AddMinutes(1)));
        Assert.Equal(1, Pricing.Days(start, start.AddHours(23).AddMinutes(59)));
        Assert.Equal(1, Pricing.Days(start, start.AddHours(24)));
        Assert.Equal(2, Pricing.Days(start, start.AddHours(24).AddSeconds(1)));
        Assert.Equal(90, Pricing.Days(start, start.AddDays(90)));
        Assert.Equal(91, Pricing.Days(start, start.AddDays(90).AddSeconds(1)));
    }

    [Theory]
    [MemberData(nameof(MoneyCases))]
    public async Task AC_13_para_sinirlari(decimal dailyAmount, int days, decimal expectedTotal)
    {
        var time = fixture.CreateClock();
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var itemId = catalog.AddItem("DE", dailyAmount, "EUR");
        var customerId = Guid.NewGuid();
        var start = BookingFixture.Now.AddHours(1);
        var end = start.AddDays(days);

        await using var db = fixture.CreateDbContext();
        var service = fixture.CreateService(db, time, catalog, availability, payment);

        var result = await service.CreateAsync(
            new CreateBookingRequest(customerId, Guid.NewGuid(), "DE", itemId, start, end));

        Assert.True(result.IsSuccess);
        Assert.Equal(days, result.Value!.Booking.Days);
        Assert.Equal(dailyAmount, result.Value.Booking.DailyAmount);
        Assert.Equal(expectedTotal, result.Value.Booking.TotalAmount);

        var stored = await db.Bookings
            .AsNoTracking()
            .SingleAsync(candidate => candidate.Id == result.Value.Booking.Id);

        Assert.Equal(expectedTotal, stored.TotalAmount);
        Assert.Equal(dailyAmount, stored.DailyAmount);
    }
}
