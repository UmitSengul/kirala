using System.Net;
using Booking.Api.Booking;
using Booking.Tests.Infrastructure;

namespace Booking.Tests;

/// <summary>
/// AC-9: HTTP yüzeyinde sahiplik. Başka müşterinin kaydı GET/cancel'de "yok" gibi davranır
/// (<c>booking.not_found</c>) ve gövde varlık sızdırmaz; reddedilen erişim yan etki bırakmaz.
/// </summary>
[Collection("booking-db")]
public class BookingHttpAccessTests(BookingFixture fixture)
{
    [Fact]
    public async Task AC_9_baska_musteri_404()
    {
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var itemId = catalog.AddItem("DE", 45.00m, "EUR");
        var ownerId = Guid.NewGuid();
        var strangerId = Guid.NewGuid();
        var start = TimeProvider.System.GetUtcNow().AddDays(2);
        var end = start.AddHours(2);

        using var factory = new BookingApiFactory(fixture.Database.ConnectionString)
            .WithPorts(catalog, availability, payment);
        using var client = factory.CreateClient();

        using var createResponse = await client.SendAsync(BookingHttp.Create(
            "DE",
            ownerId.ToString(),
            Guid.NewGuid().ToString(),
            BookingHttp.CreateBody(itemId, start, end)));

        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        using var created = await BookingHttp.ReadJsonAsync(createResponse);
        var bookingId = BookingHttp.BookingId(created);

        // AC-1: iç durum yanıta girmez (customerId/holdId/paymentReference yok).
        Assert.Equal(
            ["currency", "id", "itemId", "market", "period", "status", "total"],
            BookingHttp.PropertyNames(created.RootElement));

        using var strangerGet = await client.SendAsync(BookingHttp.Get(bookingId, strangerId.ToString()));

        Assert.Equal(HttpStatusCode.NotFound, strangerGet.StatusCode);

        using var strangerGetBody = await BookingHttp.ReadJsonAsync(strangerGet);
        Assert.Equal(BookingErrors.BookingNotFound, BookingHttp.Code(strangerGetBody));

        // Hata gövdesi de varlık sızdırmaz.
        Assert.DoesNotContain("customerId", BookingHttp.PropertyNames(strangerGetBody.RootElement));
        Assert.DoesNotContain("holdId", BookingHttp.PropertyNames(strangerGetBody.RootElement));

        using var strangerCancel = await client.SendAsync(BookingHttp.Cancel(bookingId, strangerId.ToString()));

        Assert.Equal(HttpStatusCode.NotFound, strangerCancel.StatusCode);

        using var strangerCancelBody = await BookingHttp.ReadJsonAsync(strangerCancel);
        Assert.Equal(BookingErrors.BookingNotFound, BookingHttp.Code(strangerCancelBody));

        // Reddedilen iptal hold'a dokunmadı: CancelReservation çağrılmadı.
        Assert.Equal(0, availability.CancelReservationCalls);
        Assert.False(availability.IsAvailable(itemId, start, end));

        using var ownerGet = await client.SendAsync(BookingHttp.Get(bookingId, ownerId.ToString()));

        Assert.Equal(HttpStatusCode.OK, ownerGet.StatusCode);

        using var ownerGetBody = await BookingHttp.ReadJsonAsync(ownerGet);
        Assert.Equal(bookingId, BookingHttp.BookingId(ownerGetBody));
        Assert.Equal("Confirmed", BookingHttp.Status(ownerGetBody));

        using var ownerCancel = await client.SendAsync(BookingHttp.Cancel(bookingId, ownerId.ToString()));

        Assert.Equal(HttpStatusCode.OK, ownerCancel.StatusCode);

        using var ownerCancelBody = await BookingHttp.ReadJsonAsync(ownerCancel);
        Assert.Equal("Cancelled", BookingHttp.Status(ownerCancelBody));
        Assert.Equal(1, availability.CancelReservationCalls);

        // İkinci iptal 200/aynı sonuç; yan etki yok.
        using var secondCancel = await client.SendAsync(BookingHttp.Cancel(bookingId, ownerId.ToString()));

        Assert.Equal(HttpStatusCode.OK, secondCancel.StatusCode);

        using var secondCancelBody = await BookingHttp.ReadJsonAsync(secondCancel);
        Assert.Equal("Cancelled", BookingHttp.Status(secondCancelBody));
        Assert.Equal(1, availability.CancelReservationCalls);
    }
}
