using Booking.Api.Booking;
using Booking.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Booking.Tests;

/// <summary>AC-8 (iptal + tekrar iptal) ve AC-16 (başlamış rezervasyon iptal edilemez).</summary>
[Collection("booking-db")]
public class BookingCancelTests(BookingFixture fixture)
{
    [Fact]
    public async Task AC_8_iptal_ve_ikinci_iptal_idempotent()
    {
        var time = fixture.CreateClock();
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var itemId = catalog.AddItem("DE", 45.00m, "EUR");
        var customerId = Guid.NewGuid();
        var start = BookingFixture.Now.AddHours(1);
        var end = start.AddHours(2);

        await using var db = fixture.CreateDbContext();
        var service = fixture.CreateService(db, time, catalog, availability, payment);

        var created = await service.CreateAsync(
            new CreateBookingRequest(customerId, Guid.NewGuid(), "DE", itemId, start, end));

        Assert.True(created.IsSuccess);

        var bookingId = created.Value!.Booking.Id;
        var holdId = created.Value.Booking.HoldId!.Value;

        await using var beforeDb = fixture.CreateDbContext();
        var eventsBefore = await beforeDb.BookingEvents.CountAsync(entity => entity.BookingId == bookingId);
        var outboxBefore = (await beforeDb.OutboxMessages.AsNoTracking().ToListAsync())
            .Count(message => OutboxReader.BookingId(message.Payload) == bookingId);

        Assert.Equal(2, eventsBefore); // created + confirmed
        Assert.Equal(1, outboxBefore); // confirmed

        var cancelled = await service.CancelAsync(bookingId, customerId);

        Assert.True(cancelled.IsSuccess);
        Assert.Equal(BookingStatus.Cancelled, cancelled.Value!.Status);
        Assert.Equal(CancellationReasons.CustomerCancelled, cancelled.Value.CancellationReason);

        var hold = availability.FindHold(holdId);
        Assert.NotNull(hold);
        Assert.Equal(HoldState.Released, hold!.State);
        Assert.True(availability.IsAvailable(itemId, start, end));

        await using var afterDb = fixture.CreateDbContext();
        var stored = await afterDb.Bookings.AsNoTracking().SingleAsync(candidate => candidate.Id == bookingId);
        Assert.Equal(BookingStatus.Cancelled, stored.Status);
        Assert.Equal(CancellationReasons.CustomerCancelled, stored.CancellationReason);

        var eventsAfter = await afterDb.BookingEvents.CountAsync(entity => entity.BookingId == bookingId);
        var outboxAfter = (await afterDb.OutboxMessages.AsNoTracking().ToListAsync())
            .Count(message => OutboxReader.BookingId(message.Payload) == bookingId);

        Assert.Equal(3, eventsAfter); // created + confirmed + cancelled
        Assert.Equal(2, outboxAfter); // confirmed + cancelled
        Assert.Equal(1, availability.CancelReservationCalls);
        Assert.Equal(0, availability.ReleaseHoldCalls);
        Assert.Equal(CancellationReasons.CustomerCancelled, availability.LastCancelReservationReason);
        Assert.Equal(bookingId, availability.LastCancelReservationBookingId);

        // İkinci iptal: 200/aynı sonuç, yan etki yok.
        var second = await service.CancelAsync(bookingId, customerId);

        Assert.True(second.IsSuccess);
        var secondBooking = second.Value!;
        Assert.Equal(bookingId, secondBooking.Id);
        Assert.Equal(BookingStatus.Cancelled, secondBooking.Status);

        await using var finalDb = fixture.CreateDbContext();

        Assert.Equal(
            eventsAfter,
            await finalDb.BookingEvents.CountAsync(entity => entity.BookingId == bookingId));
        Assert.Equal(
            outboxAfter,
            (await finalDb.OutboxMessages.AsNoTracking().ToListAsync())
                .Count(message => OutboxReader.BookingId(message.Payload) == bookingId));
        Assert.Equal(1, availability.CancelReservationCalls);
        Assert.Equal(0, availability.ReleaseHoldCalls);
    }

    [Fact]
    public async Task AC_16_baslamis_rezervasyon_iptal_edilemez()
    {
        var time = fixture.CreateClock();
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var itemId = catalog.AddItem("DE", 45.00m, "EUR");
        var customerId = Guid.NewGuid();
        var start = BookingFixture.Now.AddHours(1);
        var end = start.AddHours(2);

        await using var db = fixture.CreateDbContext();
        var service = fixture.CreateService(db, time, catalog, availability, payment);

        var created = await service.CreateAsync(
            new CreateBookingRequest(customerId, Guid.NewGuid(), "DE", itemId, start, end));

        Assert.True(created.IsSuccess);

        var bookingId = created.Value!.Booking.Id;
        var holdId = created.Value.Booking.HoldId!.Value;

        await using var beforeDb = fixture.CreateDbContext();
        var eventsBefore = await beforeDb.BookingEvents.CountAsync(entity => entity.BookingId == bookingId);
        var outboxBefore = (await beforeDb.OutboxMessages.AsNoTracking().ToListAsync())
            .Count(message => OutboxReader.BookingId(message.Payload) == bookingId);

        // Tam başlangıç anı: pencere kapalı (Period.Start > now gerekir).
        time.SetUtcNow(start);

        var atStart = await service.CancelAsync(bookingId, customerId);

        Assert.False(atStart.IsSuccess);
        Assert.Equal(BookingErrors.CancelWindowClosed, atStart.Error);

        // Başladıktan sonra da kapalı.
        time.SetUtcNow(start.AddSeconds(1));

        var started = await service.CancelAsync(bookingId, customerId);

        Assert.False(started.IsSuccess);
        Assert.Equal(BookingErrors.CancelWindowClosed, started.Error);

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

        Assert.Equal(
            eventsBefore,
            await verifyDb.BookingEvents.CountAsync(entity => entity.BookingId == bookingId));
        Assert.Equal(
            outboxBefore,
            (await verifyDb.OutboxMessages.AsNoTracking().ToListAsync())
                .Count(message => OutboxReader.BookingId(message.Payload) == bookingId));
    }
}
