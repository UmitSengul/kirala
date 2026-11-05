using System.Text.Json;
using Booking.Api.Booking;
using Booking.Api.Data;
using Booking.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using BookingEntity = Booking.Api.Booking.Booking;

namespace Booking.Tests;

/// <summary>AC-11 (transaction rollback) + D-P3-11 olay zarfı sözleşme uyumu.</summary>
[Collection("booking-db")]
public class BookingOutboxTests(BookingFixture fixture)
{
    [Fact]
    public async Task AC_11_outbox_rollback_durumu_da_geri_alir()
    {
        var time = fixture.CreateClock();
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();

        var seeded = SeedConfirmedBooking();

        await using (var seedDb = fixture.CreateDbContext())
        {
            seedDb.Bookings.Add(seeded);
            await seedDb.SaveChangesAsync();
        }

        int outboxBefore;
        await using (var beforeDb = fixture.CreateDbContext())
        {
            outboxBefore = await beforeDb.OutboxMessages.CountAsync();
        }

        var options = new DbContextOptionsBuilder<BookingDbContext>()
            .UseNpgsql(fixture.Database.ConnectionString)
            .AddInterceptors(new OutboxInsertFailingInterceptor())
            .Options;

        await using var failingDb = new BookingDbContext(options);
        var service = fixture.CreateService(failingDb, time, catalog, availability, payment);

        var exception = await Assert.ThrowsAnyAsync<Exception>(
            () => service.CancelAsync(seeded.Id, seeded.CustomerId));

        Assert.Contains("outbox", exception.ToString(), StringComparison.OrdinalIgnoreCase);

        await using var verifyDb = fixture.CreateDbContext();

        var stored = await verifyDb.Bookings
            .AsNoTracking()
            .SingleAsync(candidate => candidate.Id == seeded.Id);

        Assert.Equal(BookingStatus.Confirmed, stored.Status);
        Assert.Null(stored.CancellationReason);
        Assert.Equal(seeded.HoldId, stored.HoldId);

        // Üçü de yok: durum değişmedi, booking_events satırı yok, outbox satırı yok.
        Assert.Equal(0, await verifyDb.BookingEvents.CountAsync(entity => entity.BookingId == seeded.Id));
        Assert.Equal(outboxBefore, await verifyDb.OutboxMessages.CountAsync());

        // Durum commit edilmediği için hold serbest bırakma da çağrılmadı.
        Assert.Equal(0, availability.ReleaseHoldCalls);
        Assert.Equal(0, availability.CancelReservationCalls);
    }

    [Fact]
    public async Task D_P3_11_confirmed_payload_semaya_uyar()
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
        var messages = await db.OutboxMessages.AsNoTracking().ToListAsync();
        var outbox = OutboxReader.FindFor(messages, bookingId);

        Assert.NotNull(outbox);
        Assert.Equal("booking.confirmed", outbox!.Type);

        using var document = JsonDocument.Parse(outbox.Payload);
        var root = document.RootElement;

        Assert.Equal(
            new[] { "eventId", "occurredAt", "payload", "producer", "schemaVersion", "traceId", "type" },
            Names(root));

        Assert.Equal(outbox.Id, root.GetProperty("eventId").GetGuid());
        Assert.Equal("booking.confirmed", root.GetProperty("type").GetString());
        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("booking", root.GetProperty("producer").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("traceId").GetString()));
        Assert.NotEqual(default, root.GetProperty("occurredAt").GetDateTimeOffset());

        var payload = root.GetProperty("payload");

        Assert.Equal(
            new[] { "bookingId", "customerId", "itemId", "marketId", "period", "total", "vendorId" },
            Names(payload));

        Assert.Equal(bookingId, payload.GetProperty("bookingId").GetGuid());
        Assert.Equal(itemId, payload.GetProperty("itemId").GetGuid());
        Assert.Equal(customerId, payload.GetProperty("customerId").GetGuid());
        Assert.Equal(catalog.DefaultVendorIdValue, payload.GetProperty("vendorId").GetGuid());
        Assert.Equal("DE", payload.GetProperty("marketId").GetString());
        Assert.Equal(start, payload.GetProperty("period").GetProperty("start").GetDateTimeOffset());
        Assert.Equal(end, payload.GetProperty("period").GetProperty("end").GetDateTimeOffset());
        Assert.Equal(45.00m, payload.GetProperty("total").GetProperty("amount").GetDecimal());
        Assert.Equal("EUR", payload.GetProperty("total").GetProperty("currency").GetString());
    }

    [Fact]
    public async Task D_P3_11_cancelled_payload_semaya_uyar()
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
        var cancelled = await service.CancelAsync(bookingId, customerId);
        Assert.True(cancelled.IsSuccess);

        var messages = await db.OutboxMessages.AsNoTracking().ToListAsync();
        var outbox = messages.Single(message => message.Type == "booking.cancelled"
            && OutboxReader.BookingId(message.Payload) == bookingId);

        using var document = JsonDocument.Parse(outbox.Payload);
        var root = document.RootElement;
        var payload = root.GetProperty("payload");

        Assert.Equal(
            new[] { "bookingId", "customerId", "itemId", "marketId", "period", "reason", "total", "vendorId" },
            Names(payload));

        Assert.Equal("booking.cancelled", root.GetProperty("type").GetString());
        Assert.Equal("booking", root.GetProperty("producer").GetString());
        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());

        var reason = payload.GetProperty("reason").GetString();
        Assert.Equal(CancellationReasons.CustomerCancelled, reason);
        Assert.Contains(reason, new[]
        {
            CancellationReasons.CustomerCancelled,
            CancellationReasons.PaymentDeclined,
            CancellationReasons.PaymentUnavailable,
            CancellationReasons.ConfirmFailed,
            CancellationReasons.HoldExpired,
        });

        Assert.Equal(45.00m, payload.GetProperty("total").GetProperty("amount").GetDecimal());
        Assert.Equal("EUR", payload.GetProperty("total").GetProperty("currency").GetString());
    }

    private static BookingEntity SeedConfirmedBooking() => new()
    {
        Id = Guid.NewGuid(),
        CustomerId = Guid.NewGuid(),
        ItemId = Guid.NewGuid(),
        VendorId = Guid.NewGuid(),
        Market = "DE",
        Currency = "EUR",
        DailyAmount = 10.00m,
        Days = 1,
        TotalAmount = 10.00m,
        PeriodStart = BookingFixture.Now.AddHours(1),
        PeriodEnd = BookingFixture.Now.AddHours(2),
        Status = BookingStatus.Confirmed,
        HoldId = Guid.NewGuid(),
        PaymentReference = "pay_seed",
        IdempotencyKey = Guid.NewGuid(),
        RequestHash = "seed",
        CreatedAt = BookingFixture.Now,
        UpdatedAt = BookingFixture.Now,
    };

    private static string[] Names(JsonElement element)
        => element
            .EnumerateObject()
            .Select(property => property.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
}
