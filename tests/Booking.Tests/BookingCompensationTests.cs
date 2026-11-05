using System.Text.Json;
using Booking.Api.Booking;
using Booking.Api.Booking.Payments;
using Booking.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Booking.Tests;

/// <summary>AC-5 (telafi silme), AC-6 (ödeme reddi), AC-7 (ödeme hatası).</summary>
[Collection("booking-db")]
public class BookingCompensationTests(BookingFixture fixture)
{
    [Fact]
    public async Task AC_5_cakisan_aralik_409_ve_ilk_booking_etkilenmez()
    {
        var time = fixture.CreateClock();
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var itemId = catalog.AddItem("DE", 45.00m, "EUR");
        var start = BookingFixture.Now.AddHours(1);
        var end = start.AddHours(2);

        await using var db = fixture.CreateDbContext();
        var service = fixture.CreateService(db, time, catalog, availability, payment);

        var firstRequest = new CreateBookingRequest(Guid.NewGuid(), Guid.NewGuid(), "DE", itemId, start, end);
        var first = await service.CreateAsync(firstRequest);

        Assert.True(first.IsSuccess);

        var firstId = first.Value!.Booking.Id;
        var firstHoldId = first.Value.Booking.HoldId;

        await using var beforeDb = fixture.CreateDbContext();
        var bookingsBefore = await beforeDb.Bookings.CountAsync();
        var eventsBefore = await beforeDb.BookingEvents.CountAsync();

        var secondCustomerId = Guid.NewGuid();
        var secondRequest = new CreateBookingRequest(
            secondCustomerId, Guid.NewGuid(), "DE", itemId, start, end);

        var second = await service.CreateAsync(secondRequest);

        Assert.False(second.IsSuccess);
        Assert.Equal(BookingErrors.AvailabilityConflict, second.Error);

        await using var afterDb = fixture.CreateDbContext();

        // AC-5: ikinci booking hiç oluşmaz; tx1 satırı + created event'i telafi ile silinir.
        Assert.Equal(bookingsBefore, await afterDb.Bookings.CountAsync());
        Assert.Equal(eventsBefore, await afterDb.BookingEvents.CountAsync());
        Assert.Equal(0, await afterDb.Bookings.CountAsync(candidate => candidate.CustomerId == secondCustomerId));
        Assert.Equal(1, availability.TotalHoldCount);

        var firstStored = await afterDb.Bookings.AsNoTracking().SingleAsync(candidate => candidate.Id == firstId);
        Assert.Equal(BookingStatus.Confirmed, firstStored.Status);
        Assert.Equal(firstHoldId, firstStored.HoldId);

        // Aynı anahtarla tekrar deneme temiz bir deneme başlatır: yine 409, yine satır kalmaz.
        var retry = await service.CreateAsync(secondRequest);

        Assert.False(retry.IsSuccess);
        Assert.Equal(BookingErrors.AvailabilityConflict, retry.Error);
        Assert.Equal(bookingsBefore, await afterDb.Bookings.CountAsync());
        Assert.Equal(eventsBefore, await afterDb.BookingEvents.CountAsync());
        Assert.Equal(3, availability.CreateHoldCalls);
        Assert.Equal(1, availability.TotalHoldCount);
    }

    [Fact]
    public async Task AC_6_odeme_reddi_hold_serbest()
    {
        var time = fixture.CreateClock();
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment(decline: true);
        var itemId = catalog.AddItem("DE", 45.00m, "EUR");
        var customerId = Guid.NewGuid();
        var idempotencyKey = Guid.NewGuid();
        var start = BookingFixture.Now.AddHours(1);
        var end = start.AddHours(2);

        await using var db = fixture.CreateDbContext();
        var service = fixture.CreateService(db, time, catalog, availability, payment);

        var result = await service.CreateAsync(
            new CreateBookingRequest(customerId, idempotencyKey, "DE", itemId, start, end));

        Assert.False(result.IsSuccess);
        Assert.Equal(BookingErrors.PaymentDeclined, result.Error);
        Assert.Equal(1, payment.AuthorizeCalls);
        Assert.Equal(0, payment.VoidCalls);

        await using var verifyDb = fixture.CreateDbContext();

        var stored = await verifyDb.Bookings
            .AsNoTracking()
            .SingleAsync(candidate => candidate.CustomerId == customerId
                && candidate.IdempotencyKey == idempotencyKey);

        Assert.Equal(BookingStatus.Cancelled, stored.Status);
        Assert.Equal(CancellationReasons.PaymentDeclined, stored.CancellationReason);
        Assert.NotNull(stored.HoldId);

        var hold = availability.FindHold(stored.HoldId!.Value);
        Assert.NotNull(hold);
        Assert.Equal(HoldState.Released, hold!.State);
        Assert.True(availability.IsAvailable(itemId, start, end));

        var outbox = OutboxReader.FindFor(
            await verifyDb.OutboxMessages.AsNoTracking().ToListAsync(), stored.Id);
        Assert.NotNull(outbox);
        Assert.Equal("booking.cancelled", outbox!.Type);

        using var document = JsonDocument.Parse(outbox.Payload);
        Assert.Equal(
            CancellationReasons.PaymentDeclined,
            document.RootElement.GetProperty("payload").GetProperty("reason").GetString());

        // Create-saga telafisi ReleaseHold kullanır (CancelReservation değil).
        Assert.Equal(1, availability.ReleaseHoldCalls);
        Assert.Equal(0, availability.CancelReservationCalls);

        // Aralık gerçekten yeniden kiralanabilir.
        await using var rebookDb = fixture.CreateDbContext();
        var rebookService = fixture.CreateService(rebookDb, time, catalog, availability, new FakePayment());
        var rebook = await rebookService.CreateAsync(new CreateBookingRequest(
            Guid.NewGuid(), Guid.NewGuid(), "DE", itemId, start, end));

        Assert.True(rebook.IsSuccess);
        Assert.Equal(2, availability.CreateHoldCalls);
    }

    [Fact]
    public async Task AC_7_odeme_hatasi_hold_serbest_503()
    {
        var time = fixture.CreateClock();
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new UnavailablePaymentGateway();
        var itemId = catalog.AddItem("DE", 45.00m, "EUR");
        var customerId = Guid.NewGuid();
        var idempotencyKey = Guid.NewGuid();
        var start = BookingFixture.Now.AddHours(1);
        var end = start.AddHours(2);

        await using var db = fixture.CreateDbContext();
        var service = fixture.CreateService(db, time, catalog, availability, payment);

        var result = await service.CreateAsync(
            new CreateBookingRequest(customerId, idempotencyKey, "DE", itemId, start, end));

        Assert.False(result.IsSuccess);
        Assert.Equal(BookingErrors.PaymentUnavailable, result.Error);

        await using var verifyDb = fixture.CreateDbContext();

        var stored = await verifyDb.Bookings
            .AsNoTracking()
            .SingleAsync(candidate => candidate.CustomerId == customerId
                && candidate.IdempotencyKey == idempotencyKey);

        Assert.Equal(BookingStatus.Cancelled, stored.Status);
        Assert.Equal(CancellationReasons.PaymentUnavailable, stored.CancellationReason);
        Assert.NotNull(stored.HoldId);

        var hold = availability.FindHold(stored.HoldId!.Value);
        Assert.NotNull(hold);
        Assert.Equal(HoldState.Released, hold!.State);
        Assert.True(availability.IsAvailable(itemId, start, end));

        var outbox = OutboxReader.FindFor(
            await verifyDb.OutboxMessages.AsNoTracking().ToListAsync(), stored.Id);
        Assert.NotNull(outbox);

        using var document = JsonDocument.Parse(outbox!.Payload);
        Assert.Equal(
            CancellationReasons.PaymentUnavailable,
            document.RootElement.GetProperty("payload").GetProperty("reason").GetString());

        // Create-saga telafisi ReleaseHold kullanır (CancelReservation değil).
        Assert.Equal(1, availability.ReleaseHoldCalls);
        Assert.Equal(0, availability.CancelReservationCalls);
    }
}
