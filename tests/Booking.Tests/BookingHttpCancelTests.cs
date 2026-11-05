using System.Net;
using Booking.Api.Booking;
using Booking.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Booking.Tests;

/// <summary>
/// AC-16 HTTP yüzeyi: başlamış rezervasyon iptali <c>409 booking.cancel_window_closed</c>;
/// durum <c>Confirmed</c> kalır, hold serbest bırakılmaz (ekipman kullanımda).
/// </summary>
[Collection("booking-db")]
public class BookingHttpCancelTests(BookingFixture fixture)
{
    [Fact]
    public async Task AC_16_http_baslamis_rezervasyon_iptal_edilemez()
    {
        var clock = fixture.CreateClock();
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var itemId = catalog.AddItem("DE", 45.00m, "EUR");
        var customerId = Guid.NewGuid();
        var start = BookingFixture.Now.AddHours(2);

        using var factory = new BookingApiFactory(fixture.Database.ConnectionString)
            .WithPorts(catalog, availability, payment, clock);
        using var client = factory.CreateClient();

        using var createResponse = await client.SendAsync(BookingHttp.Create(
            "DE",
            customerId.ToString(),
            Guid.NewGuid().ToString(),
            BookingHttp.CreateBody(itemId, start, start.AddHours(2))));

        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        using var createdBody = await BookingHttp.ReadJsonAsync(createResponse);
        var bookingId = BookingHttp.BookingId(createdBody);

        // Tam başlangıç anı: pencere kapalı (Period.Start > now gerekir).
        clock.SetUtcNow(start);

        using var response = await client.SendAsync(BookingHttp.Cancel(bookingId, customerId.ToString()));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);

        using var body = await BookingHttp.ReadJsonAsync(response);

        Assert.Equal(BookingErrors.CancelWindowClosed, BookingHttp.Code(body));

        await using (var db = fixture.CreateDbContext())
        {
            var stored = await db.Bookings.AsNoTracking().SingleAsync(candidate => candidate.Id == bookingId);

            Assert.Equal(BookingStatus.Confirmed, stored.Status);
        }

        // Hold serbest bırakılmadı (ekipman kullanımda).
        Assert.Equal(0, availability.CancelReservationCalls);
        Assert.False(availability.IsAvailable(itemId, start, start.AddHours(2)));
    }
}
