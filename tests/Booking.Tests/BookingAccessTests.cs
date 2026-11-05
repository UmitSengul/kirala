using Booking.Api.Booking;
using Booking.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Booking.Tests;

/// <summary>AC-9: başka müşterinin kaydı GET/cancel'de "yok" gibi davranır (varlık sızdırılmaz).</summary>
[Collection("booking-db")]
public class BookingAccessTests(BookingFixture fixture)
{
    [Fact]
    public async Task AC_9_baska_musteri_404()
    {
        var time = fixture.CreateClock();
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var itemId = catalog.AddItem("DE", 45.00m, "EUR");
        var ownerId = Guid.NewGuid();
        var strangerId = Guid.NewGuid();
        var start = BookingFixture.Now.AddHours(1);
        var end = start.AddHours(2);

        await using var db = fixture.CreateDbContext();
        var service = fixture.CreateService(db, time, catalog, availability, payment);

        var created = await service.CreateAsync(
            new CreateBookingRequest(ownerId, Guid.NewGuid(), "DE", itemId, start, end));

        Assert.True(created.IsSuccess);

        var bookingId = created.Value!.Booking.Id;
        var holdId = created.Value.Booking.HoldId!.Value;

        var getByStranger = await service.GetAsync(bookingId, strangerId);
        Assert.False(getByStranger.IsSuccess);
        Assert.Equal(BookingErrors.BookingNotFound, getByStranger.Error);

        var cancelByStranger = await service.CancelAsync(bookingId, strangerId);
        Assert.False(cancelByStranger.IsSuccess);
        Assert.Equal(BookingErrors.BookingNotFound, cancelByStranger.Error);

        var randomId = await service.GetAsync(Guid.NewGuid(), ownerId);
        Assert.False(randomId.IsSuccess);
        Assert.Equal(BookingErrors.BookingNotFound, randomId.Error);

        var own = await service.GetAsync(bookingId, ownerId);
        Assert.True(own.IsSuccess);
        Assert.Equal(bookingId, own.Value!.Id);

        // Reddedilen erişimler yan etki bırakmaz.
        await using var verifyDb = fixture.CreateDbContext();
        var stored = await verifyDb.Bookings.AsNoTracking().SingleAsync(candidate => candidate.Id == bookingId);

        Assert.Equal(BookingStatus.Confirmed, stored.Status);
        Assert.Equal(holdId, stored.HoldId);

        var hold = availability.FindHold(holdId);
        Assert.NotNull(hold);
        Assert.Equal(HoldState.Confirmed, hold!.State);
        Assert.False(availability.IsAvailable(itemId, start, end));
        Assert.Equal(0, availability.ReleaseHoldCalls);
        Assert.Equal(0, availability.CancelReservationCalls);
    }
}
