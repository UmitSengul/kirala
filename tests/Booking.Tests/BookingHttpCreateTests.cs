using System.Net;
using Booking.Api.Booking;
using Booking.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Booking.Tests;

/// <summary>AC-1/AC-2 HTTP yüzeyi: 201 + Location, replay 200 + aynı id, iç durum yanıtta yok.</summary>
[Collection("booking-db")]
public class BookingHttpCreateTests(BookingFixture fixture)
{
    [Fact]
    public async Task AC_1_http_create_201_location_ve_ic_durum_yok()
    {
        var clock = fixture.CreateClock();
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var itemId = catalog.AddItem("DE", 45.00m, "EUR");
        var customerId = Guid.NewGuid();
        var start = BookingFixture.Now.AddHours(1);

        using var factory = new BookingApiFactory(fixture.Database.ConnectionString)
            .WithPorts(catalog, availability, payment, clock);
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(BookingHttp.Create(
            "DE",
            customerId.ToString(),
            Guid.NewGuid().ToString(),
            BookingHttp.CreateBody(itemId, start, start.AddHours(36))));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var body = await BookingHttp.ReadJsonAsync(response);
        var bookingId = BookingHttp.BookingId(body);

        Assert.Equal($"/api/bookings/{bookingId}", response.Headers.Location?.ToString());
        Assert.Equal("Confirmed", BookingHttp.Status(body));
        Assert.Equal(start, body.RootElement.GetProperty("period").GetProperty("start").GetDateTimeOffset());
        Assert.Equal(start.AddHours(36), body.RootElement.GetProperty("period").GetProperty("end").GetDateTimeOffset());
        Assert.Equal(90.00m, body.RootElement.GetProperty("total").GetProperty("amount").GetDecimal());
        Assert.Equal("EUR", body.RootElement.GetProperty("total").GetProperty("currency").GetString());

        // AC-1: inner state yanıtta yok.
        Assert.Equal(
            ["currency", "id", "itemId", "market", "period", "status", "total"],
            BookingHttp.PropertyNames(body.RootElement));

        await using var db = fixture.CreateDbContext();
        var stored = await db.Bookings.AsNoTracking().SingleAsync(candidate => candidate.Id == bookingId);

        Assert.NotNull(stored.HoldId);
        Assert.False(string.IsNullOrWhiteSpace(stored.PaymentReference));
    }

    [Fact]
    public async Task AC_10_pazar_trim_ve_case_insensitive()
    {
        var clock = fixture.CreateClock();
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var itemId = catalog.AddItem("DE", 45.00m, "EUR");
        var start = BookingFixture.Now.AddHours(1);

        using var factory = new BookingApiFactory(fixture.Database.ConnectionString)
            .WithPorts(catalog, availability, payment, clock);
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(BookingHttp.Create(
            "  de  ",
            Guid.NewGuid().ToString(),
            Guid.NewGuid().ToString(),
            BookingHttp.CreateBody(itemId, start, start.AddHours(2))));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var body = await BookingHttp.ReadJsonAsync(response);

        Assert.Equal("DE", body.RootElement.GetProperty("market").GetString());
    }

    [Fact]
    public async Task AC_2_http_replay_200_ayni_id()
    {
        var clock = fixture.CreateClock();
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var itemId = catalog.AddItem("DE", 45.00m, "EUR");
        var customerId = Guid.NewGuid();
        var idempotencyKey = Guid.NewGuid().ToString();
        var start = BookingFixture.Now.AddHours(1);
        var requestBody = BookingHttp.CreateBody(itemId, start, start.AddHours(2));

        using var factory = new BookingApiFactory(fixture.Database.ConnectionString)
            .WithPorts(catalog, availability, payment, clock);
        using var client = factory.CreateClient();

        using var first = await client.SendAsync(
            BookingHttp.Create("DE", customerId.ToString(), idempotencyKey, requestBody));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        using var firstBody = await BookingHttp.ReadJsonAsync(first);
        var bookingId = BookingHttp.BookingId(firstBody);

        using var replay = await client.SendAsync(
            BookingHttp.Create("DE", customerId.ToString(), idempotencyKey, requestBody));

        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Null(replay.Headers.Location);

        using var replayBody = await BookingHttp.ReadJsonAsync(replay);

        Assert.Equal(bookingId, BookingHttp.BookingId(replayBody));
        Assert.Equal("Confirmed", BookingHttp.Status(replayBody));

        // Replay dış çağrı yapmaz.
        Assert.Equal(1, catalog.Calls);
        Assert.Equal(1, availability.CreateHoldCalls);
        Assert.Equal(1, payment.AuthorizeCalls);

        await using var db = fixture.CreateDbContext();
        Assert.Equal(
            1,
            await db.Bookings.CountAsync(candidate => candidate.CustomerId == customerId));
    }
}
