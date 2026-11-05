using Booking.Api.Booking;
using Booking.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Booking.Tests;

/// <summary>AC-1, AC-2, AC-3: mutlu yol, idempotent replay ve farklı gövde çakışması.</summary>
[Collection("booking-db")]
public class BookingCreateTests(BookingFixture fixture)
{
    [Fact]
    public async Task AC_1_gecerli_istek_confirmed_doner()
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
            customerId, Guid.NewGuid(), "DE", itemId, start, start.AddHours(36)));

        Assert.True(result.IsSuccess);

        var creation = result.Value!;
        var booking = creation.Booking;
        Assert.False(creation.Replayed);
        Assert.Equal(BookingStatus.Confirmed, booking.Status);
        Assert.Equal(45.00m, booking.DailyAmount);
        Assert.Equal(2, booking.Days);
        Assert.Equal(90.00m, booking.TotalAmount);
        Assert.Equal("EUR", booking.Currency);
        Assert.Equal("DE", booking.Market);
        Assert.Equal(customerId, booking.CustomerId);
        Assert.Equal(itemId, booking.ItemId);
        Assert.Equal(start, booking.PeriodStart);
        Assert.Equal(start.AddHours(36), booking.PeriodEnd);

        // AC-1: holdId/paymentReference yanıtta gösterilmez; DB'de dolu olmalı.
        var stored = await db.Bookings
            .AsNoTracking()
            .SingleAsync(candidate => candidate.Id == booking.Id);

        Assert.Equal(BookingStatus.Confirmed, stored.Status);
        Assert.Equal(90.00m, stored.TotalAmount);
        Assert.Equal(2, stored.Days);
        Assert.Equal("EUR", stored.Currency);
        Assert.NotNull(stored.HoldId);
        Assert.False(string.IsNullOrWhiteSpace(stored.PaymentReference));

        var hold = availability.FindHold(stored.HoldId!.Value);
        Assert.NotNull(hold);
        Assert.Equal(HoldState.Confirmed, hold!.State);
    }

    [Fact]
    public async Task AC_2_ayni_anahtar_ayni_govde_tek_booking()
    {
        var time = fixture.CreateClock();
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var itemId = catalog.AddItem("DE", 45.00m, "EUR");
        var customerId = Guid.NewGuid();
        var start = BookingFixture.Now.AddHours(1);
        var request = new CreateBookingRequest(
            customerId, Guid.NewGuid(), "DE", itemId, start, start.AddHours(2));

        await using var db = fixture.CreateDbContext();
        var service = fixture.CreateService(db, time, catalog, availability, payment);

        var first = await service.CreateAsync(request);
        var second = await service.CreateAsync(request);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.False(first.Value!.Replayed);
        Assert.True(second.Value!.Replayed);
        Assert.Equal(first.Value.Booking.Id, second.Value.Booking.Id);
        Assert.Equal(BookingStatus.Confirmed, second.Value.Booking.Status);
        Assert.Equal(first.Value.Booking.TotalAmount, second.Value.Booking.TotalAmount);

        // Replay dış çağrı yapmaz.
        Assert.Equal(1, catalog.Calls);
        Assert.Equal(1, availability.CreateHoldCalls);
        Assert.Equal(1, availability.ConfirmHoldCalls);
        Assert.Equal(1, payment.AuthorizeCalls);
        Assert.Equal(1, await db.Bookings.CountAsync(candidate => candidate.CustomerId == customerId));
    }

    [Fact]
    public async Task AC_3_ayni_anahtar_farkli_govde_409()
    {
        var time = fixture.CreateClock();
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var itemId = catalog.AddItem("DE", 45.00m, "EUR");
        var customerId = Guid.NewGuid();
        var start = BookingFixture.Now.AddHours(1);
        var request = new CreateBookingRequest(
            customerId, Guid.NewGuid(), "DE", itemId, start, start.AddHours(2));

        await using var db = fixture.CreateDbContext();
        var service = fixture.CreateService(db, time, catalog, availability, payment);

        var first = await service.CreateAsync(request);
        Assert.True(first.IsSuccess);

        var conflictingRequest = request with { End = request.End.AddHours(1) };
        var second = await service.CreateAsync(conflictingRequest);

        Assert.False(second.IsSuccess);
        Assert.Equal(BookingErrors.IdempotencyConflict, second.Error);
        Assert.Equal(1, await db.Bookings.CountAsync(candidate => candidate.CustomerId == customerId));
        Assert.Equal(1, availability.CreateHoldCalls);
        Assert.Equal(1, payment.AuthorizeCalls);
    }
}
