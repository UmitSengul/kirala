using System.Text.Json;
using Booking.Api.Booking;
using Booking.Api.Booking.Ports;
using Booking.Api.Reaper;
using Booking.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BookingEntity = Booking.Api.Booking.Booking;

namespace Booking.Tests;

/// <summary>
/// AC-4…AC-7: <c>PendingPayment</c> reaper. Gerçek Postgres + <see cref="FakeTimeProvider"/> +
/// fake Availability/Payment; arka plan döngüsü testlerde kapalı, <c>RunOnceAsync</c> doğrudan çağrılır.
/// </summary>
[Collection("booking-db")]
public class PendingBookingReaperTests(BookingFixture fixture)
{
    [Fact]
    public async Task AC_4_eski_pending_iptal_edilir()
    {
        var clock = fixture.CreateClock();
        var now = clock.GetUtcNow();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var itemId = Guid.NewGuid();
        var customerId = Guid.NewGuid();
        var start = now.AddHours(1);
        var end = start.AddHours(2);

        // Envanterde gerçek bir hold: reaper bırakınca aralık yeniden müsait olmalı.
        var createdHold = Assert.IsType<HoldOutcome.Created>(
            await availability.CreateHoldAsync(
                itemId, start, end, customerId, "booking:reaper-ac4", CancellationToken.None));
        var holdId = createdHold.HoldId;

        var booking = NewBooking(
            BookingStatus.PendingPayment, now.AddMinutes(-11), now.AddMinutes(-11), holdId, customerId, itemId);
        await SeedAsync(booking);

        await using var provider = fixture.BuildReaperServiceProvider(clock, availability, payment);
        var reaper = provider.GetRequiredService<PendingBookingReaper>();

        var cancelled = await reaper.RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, cancelled);

        await using var db = fixture.CreateDbContext();
        var stored = await db.Bookings.AsNoTracking().SingleAsync(candidate => candidate.Id == booking.Id);

        Assert.Equal(BookingStatus.Cancelled, stored.Status);
        Assert.Equal(CancellationReasons.PendingTimeout, stored.CancellationReason);
        Assert.Equal(now, stored.UpdatedAt);

        // Envanter bırakıldı ve aynı aralık yeniden müsait.
        Assert.Equal(CancellationReasons.PendingTimeout, availability.LastCancelReservationReason);
        Assert.Equal(booking.Id, availability.LastCancelReservationBookingId);

        var hold = availability.FindHold(holdId);

        Assert.NotNull(hold);
        Assert.Equal(HoldState.Released, hold!.State);
        Assert.True(availability.IsAvailable(itemId, start, end));

        // Durum + booking.cancelled event + outbox aynı geçişte.
        var events = await db.BookingEvents
            .AsNoTracking()
            .Where(entity => entity.BookingId == booking.Id)
            .ToListAsync();

        var storedEvent = Assert.Single(events);

        Assert.Equal("booking.cancelled", storedEvent.Type);
        Assert.Equal(CancellationReasons.PendingTimeout, Reason(storedEvent.Payload));

        var messages = await db.OutboxMessages.AsNoTracking().ToListAsync();
        var outbox = Assert.Single(
            messages, message => OutboxReader.BookingId(message.Payload) == booking.Id);

        Assert.Equal("booking.cancelled", outbox.Type);
        Assert.Equal(CancellationReasons.PendingTimeout, Reason(outbox.Payload));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(5)]
    public async Task AC_4_pending_sayisi_sinirlari(int rowCount)
    {
        var clock = fixture.CreateClock();
        var now = clock.GetUtcNow();
        var availability = new FakeAvailability();
        var payment = new FakePayment();

        var rows = Enumerable
            .Range(0, rowCount)
            .Select(index => NewBooking(
                BookingStatus.PendingPayment,
                now.AddMinutes(-20 - index),
                now.AddMinutes(-11 - index)))
            .ToArray();

        await SeedAsync(rows);

        await using var provider = fixture.BuildReaperServiceProvider(clock, availability, payment);
        var reaper = provider.GetRequiredService<PendingBookingReaper>();

        var before = await CountsAsync();
        var cancelled = await reaper.RunOnceAsync(CancellationToken.None);
        var after = await CountsAsync();

        Assert.Equal(rowCount, cancelled);
        Assert.Equal(rowCount, after.Cancelled - before.Cancelled);

        if (rowCount == 0)
        {
            // AC-4 sınır: boş tur yan etkisiz.
            Assert.Equal(before, after);
        }
    }

    [Fact]
    public async Task AC_5_taze_ve_kesinlesmis_kayitlar_etkilenmez()
    {
        var clock = fixture.CreateClock();
        var now = clock.GetUtcNow();
        var availability = new FakeAvailability();
        var payment = new FakePayment();

        // Tam sınır (10 dk) ve taze (9 dk 59 sn) dokunulmaz; 10 dk + 1 sn iptal edilir.
        var fresh = NewBooking(
            BookingStatus.PendingPayment, now.AddMinutes(-10), now.AddMinutes(-9).AddSeconds(-59));
        var boundary = NewBooking(BookingStatus.PendingPayment, now.AddMinutes(-11), now.AddMinutes(-10));
        var stale = NewBooking(
            BookingStatus.PendingPayment, now.AddMinutes(-12), now.AddMinutes(-10).AddSeconds(-1));
        var confirmed = NewBooking(
            BookingStatus.Confirmed, now.AddMinutes(-12), now.AddMinutes(-10).AddSeconds(-1));

        await SeedAsync(fresh, boundary, stale, confirmed);

        await using var provider = fixture.BuildReaperServiceProvider(clock, availability, payment);
        var reaper = provider.GetRequiredService<PendingBookingReaper>();

        Assert.Equal(1, await reaper.RunOnceAsync(CancellationToken.None));

        await using var db = fixture.CreateDbContext();
        var stored = await db.Bookings
            .AsNoTracking()
            .Where(candidate => candidate.Id == fresh.Id
                || candidate.Id == boundary.Id
                || candidate.Id == stale.Id
                || candidate.Id == confirmed.Id)
            .ToDictionaryAsync(candidate => candidate.Id);

        Assert.Equal(BookingStatus.PendingPayment, stored[fresh.Id].Status);
        Assert.Null(stored[fresh.Id].CancellationReason);
        Assert.Equal(now.AddMinutes(-9).AddSeconds(-59), stored[fresh.Id].UpdatedAt);

        Assert.Equal(BookingStatus.PendingPayment, stored[boundary.Id].Status);
        Assert.Null(stored[boundary.Id].CancellationReason);
        Assert.Equal(now.AddMinutes(-10), stored[boundary.Id].UpdatedAt);

        Assert.Equal(BookingStatus.Confirmed, stored[confirmed.Id].Status);
        Assert.Null(stored[confirmed.Id].CancellationReason);

        Assert.Equal(BookingStatus.Cancelled, stored[stale.Id].Status);
        Assert.Equal(CancellationReasons.PendingTimeout, stored[stale.Id].CancellationReason);

        // Yalnız bayat kayıt için tek outbox/event.
        var messages = await db.OutboxMessages.AsNoTracking().ToListAsync();

        Assert.Single(messages, message => OutboxReader.BookingId(message.Payload) == stale.Id);
        Assert.DoesNotContain(messages, message => OutboxReader.BookingId(message.Payload) == fresh.Id);
        Assert.DoesNotContain(messages, message => OutboxReader.BookingId(message.Payload) == boundary.Id);
        Assert.DoesNotContain(messages, message => OutboxReader.BookingId(message.Payload) == confirmed.Id);

        Assert.Equal(
            new[] { "booking.cancelled" },
            await db.BookingEvents
                .AsNoTracking()
                .Where(entity => entity.BookingId == stale.Id)
                .Select(entity => entity.Type)
                .ToListAsync());

        Assert.False(await db.BookingEvents.AsNoTracking().AnyAsync(entity => entity.BookingId == fresh.Id));
        Assert.False(await db.BookingEvents.AsNoTracking().AnyAsync(entity => entity.BookingId == boundary.Id));
        Assert.False(await db.BookingEvents.AsNoTracking().AnyAsync(entity => entity.BookingId == confirmed.Id));
    }

    [Fact]
    public async Task AC_6_iptal_ile_yaris_tek_gecis()
    {
        var clock = fixture.CreateClock();
        var now = clock.GetUtcNow();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var itemId = Guid.NewGuid();
        var customerId = Guid.NewGuid();
        var start = now.AddHours(1);
        var end = start.AddHours(2);

        var createdHold = Assert.IsType<HoldOutcome.Created>(
            await availability.CreateHoldAsync(
                itemId, start, end, customerId, "booking:reaper-ac6", CancellationToken.None));

        // Bayat satır: tx1 sonrası çökme gibi yalnız booking.created event'i var.
        var booking = NewBooking(
            BookingStatus.PendingPayment, now.AddMinutes(-11), now.AddMinutes(-11),
            createdHold.HoldId, customerId, itemId);

        await SeedAsync(booking);
        await SeedCreatedEventAsync(booking, now.AddMinutes(-11));

        await using var customerDb = fixture.CreateDbContext();
        var customerService = fixture.CreateService(customerDb, clock, new FakeCatalog(), availability, payment);

        // Reaper envanteri bırakmadan önce müşteri iptali commit eder; reaper'ın guard'ı 0 satır görür.
        availability.BeforeCancelReservation = async cancellationToken =>
        {
            var result = await customerService.CancelAsync(booking.Id, customerId, cancellationToken);
            Assert.True(result.IsSuccess);
        };

        await using var provider = fixture.BuildReaperServiceProvider(clock, availability, payment);
        var reaper = provider.GetRequiredService<PendingBookingReaper>();

        Assert.Equal(0, await reaper.RunOnceAsync(CancellationToken.None));

        await using var db = fixture.CreateDbContext();
        var stored = await db.Bookings.AsNoTracking().SingleAsync(candidate => candidate.Id == booking.Id);

        // Müşteri iptali kazandı: durum ve tek outbox onun; reaper yan etki bırakmaz.
        Assert.Equal(BookingStatus.Cancelled, stored.Status);
        Assert.Equal(CancellationReasons.CustomerCancelled, stored.CancellationReason);

        var events = await db.BookingEvents
            .AsNoTracking()
            .Where(entity => entity.BookingId == booking.Id)
            .ToListAsync();

        Assert.Equal(2, events.Count); // created + customer cancelled
        Assert.DoesNotContain(events, entity => entity.Type == "booking.compensation_failed");
        Assert.DoesNotContain(
            events,
            entity => entity.Type == "booking.cancelled"
                && Reason(entity.Payload) == CancellationReasons.PendingTimeout);

        var messages = await db.OutboxMessages.AsNoTracking().ToListAsync();
        var outbox = Assert.Single(
            messages, message => OutboxReader.BookingId(message.Payload) == booking.Id);

        Assert.Equal("booking.cancelled", outbox.Type);
        Assert.Equal(CancellationReasons.CustomerCancelled, Reason(outbox.Payload));
    }

    [Fact]
    public async Task AC_7_envanter_yoksa_da_iptal_edilir()
    {
        var clock = fixture.CreateClock();
        var now = clock.GetUtcNow();
        var availability = new FakeAvailability();
        var payment = new FakePayment();

        // HoldId kayıtlı ama Availability'de yok → CancelReservation NotFound (yan etki değil).
        var booking = NewBooking(
            BookingStatus.PendingPayment, now.AddMinutes(-11), now.AddMinutes(-11), Guid.NewGuid());
        await SeedAsync(booking);

        await using var provider = fixture.BuildReaperServiceProvider(clock, availability, payment);
        var reaper = provider.GetRequiredService<PendingBookingReaper>();

        Assert.Equal(1, await reaper.RunOnceAsync(CancellationToken.None));
        Assert.Equal(1, availability.CancelReservationCalls);

        await using var db = fixture.CreateDbContext();
        var stored = await db.Bookings.AsNoTracking().SingleAsync(candidate => candidate.Id == booking.Id);

        Assert.Equal(BookingStatus.Cancelled, stored.Status);
        Assert.Equal(CancellationReasons.PendingTimeout, stored.CancellationReason);

        var events = await db.BookingEvents
            .AsNoTracking()
            .Where(entity => entity.BookingId == booking.Id)
            .Select(entity => entity.Type)
            .ToListAsync();

        // AC-7: NotFound telafi hatası olarak kaydedilmez.
        Assert.Equal(new[] { "booking.cancelled" }, events);

        var messages = await db.OutboxMessages.AsNoTracking().ToListAsync();
        var outbox = Assert.Single(
            messages, message => OutboxReader.BookingId(message.Payload) == booking.Id);

        Assert.Equal(CancellationReasons.PendingTimeout, Reason(outbox.Payload));
    }

    [Fact]
    public async Task AC_7_envanter_hatasi_kaydedilir_ve_iptal_tamamlanir()
    {
        var clock = fixture.CreateClock();
        var now = clock.GetUtcNow();
        var availability = new FakeAvailability { FailCancelReservation = true };
        var payment = new FakePayment();

        var booking = NewBooking(
            BookingStatus.PendingPayment, now.AddMinutes(-11), now.AddMinutes(-11), Guid.NewGuid());
        await SeedAsync(booking);

        await using var provider = fixture.BuildReaperServiceProvider(clock, availability, payment);
        var reaper = provider.GetRequiredService<PendingBookingReaper>();

        Assert.Equal(1, await reaper.RunOnceAsync(CancellationToken.None));

        await using var db = fixture.CreateDbContext();
        var stored = await db.Bookings.AsNoTracking().SingleAsync(candidate => candidate.Id == booking.Id);

        // Envanter bırakılamadı ama kayıt PendingPayment'ta asılı kalmaz.
        Assert.Equal(BookingStatus.Cancelled, stored.Status);
        Assert.Equal(CancellationReasons.PendingTimeout, stored.CancellationReason);

        var events = await db.BookingEvents
            .AsNoTracking()
            .Where(entity => entity.BookingId == booking.Id)
            .ToListAsync();

        Assert.Equal(2, events.Count);
        Assert.Contains(events, entity => entity.Type == "booking.cancelled");
        Assert.Contains(events, entity => entity.Type == "booking.compensation_failed");
    }

    [Fact]
    public async Task AC_4_batch_siniri_uygulanir()
    {
        var clock = fixture.CreateClock();
        var now = clock.GetUtcNow();
        var availability = new FakeAvailability();
        var payment = new FakePayment();

        var rows = Enumerable
            .Range(0, 5)
            .Select(index => NewBooking(
                BookingStatus.PendingPayment,
                now.AddMinutes(-20 - index),
                now.AddMinutes(-11 - index)))
            .ToArray();

        await SeedAsync(rows);

        await using var provider = fixture.BuildReaperServiceProvider(
            clock,
            availability,
            payment,
            new ReaperOptions { Enabled = false, PendingTimeoutMinutes = 10, BatchSize = 2 });
        var reaper = provider.GetRequiredService<PendingBookingReaper>();

        Assert.Equal(2, await reaper.RunOnceAsync(CancellationToken.None));
        Assert.Equal(2, await reaper.RunOnceAsync(CancellationToken.None));
        Assert.Equal(1, await reaper.RunOnceAsync(CancellationToken.None));

        var ids = rows.Select(row => row.Id).ToArray();

        await using var db = fixture.CreateDbContext();
        Assert.Equal(
            5,
            await db.Bookings.CountAsync(candidate => ids.Contains(candidate.Id)
                && candidate.Status == BookingStatus.Cancelled));
    }

    private async Task SeedAsync(params BookingEntity[] rows)
    {
        if (rows.Length == 0)
        {
            return;
        }

        await using var db = fixture.CreateDbContext();
        db.Bookings.AddRange(rows);
        await db.SaveChangesAsync();
    }

    private async Task SeedCreatedEventAsync(BookingEntity booking, DateTimeOffset occurredAt)
    {
        var created = BookingEvents.Created(booking, "seed", occurredAt);

        await using var db = fixture.CreateDbContext();
        db.BookingEvents.Add(new BookingEvent
        {
            BookingId = booking.Id,
            Type = created.Type,
            Payload = created.Json,
            OccurredAt = created.OccurredAt,
        });
        await db.SaveChangesAsync();
    }

    private async Task<Counts> CountsAsync()
    {
        await using var db = fixture.CreateDbContext();

        return new Counts(
            await db.Bookings.CountAsync(),
            await db.BookingEvents.CountAsync(),
            await db.OutboxMessages.CountAsync(),
            await db.Bookings.CountAsync(candidate => candidate.Status == BookingStatus.Cancelled));
    }

    private static BookingEntity NewBooking(
        BookingStatus status,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt,
        Guid? holdId = null,
        Guid? customerId = null,
        Guid? itemId = null)
    {
        var start = BookingFixture.Now.AddHours(1);

        return new BookingEntity
        {
            Id = Guid.NewGuid(),
            CustomerId = customerId ?? Guid.NewGuid(),
            ItemId = itemId ?? Guid.NewGuid(),
            VendorId = Guid.NewGuid(),
            Market = "DE",
            Currency = "EUR",
            DailyAmount = 45.00m,
            Days = 1,
            TotalAmount = 45.00m,
            PeriodStart = start,
            PeriodEnd = start.AddHours(2),
            Status = status,
            HoldId = holdId,
            IdempotencyKey = Guid.NewGuid(),
            RequestHash = "reaper-seed",
            CreatedAt = createdAt,
            UpdatedAt = updatedAt,
        };
    }

    private static string? Reason(string payload)
    {
        using var document = JsonDocument.Parse(payload);

        return document.RootElement.GetProperty("payload").GetProperty("reason").GetString();
    }

    private sealed record Counts(int Bookings, int Events, int Outbox, int Cancelled);
}
