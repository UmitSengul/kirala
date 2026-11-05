using System.Net;
using Booking.Api.Booking;
using Booking.Api.Booking.Clients;
using Booking.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Booking.Tests;

/// <summary>
/// AC-14: pazar sınırı **gerçek** Catalog TestServer'ı üzerinden. DE pazarında US ürünü
/// <c>404 item.not_found</c>; Catalog düşükken <c>503 catalog.unavailable</c>. Fake yok.
/// </summary>
[Collection("booking-db")]
public sealed class BookingCatalogTests(BookingFixture fixture) : IAsyncLifetime
{
    private static readonly Guid DeItemId = Guid.Parse("11111111-1111-1111-1111-111111111101");
    private static readonly Guid UsItemId = Guid.Parse("22222222-2222-2222-2222-222222222201");

    private CatalogTestHost _catalog = null!;

    public async Task InitializeAsync() => _catalog = await CatalogTestHost.StartAsync();

    public async Task DisposeAsync() => await _catalog.DisposeAsync();

    [Fact]
    public async Task AC_14_baska_pazar_urunu_404()
    {
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var customerId = Guid.NewGuid();
        var start = TimeProvider.System.GetUtcNow().AddDays(2);
        var realCatalog = new CatalogHttpClient(_catalog.Client, NullLogger<CatalogHttpClient>.Instance);

        using var factory = new BookingApiFactory(fixture.Database.ConnectionString)
            .WithPorts(realCatalog, availability, payment);
        using var client = factory.CreateClient();

        using var wrongMarket = await client.SendAsync(BookingHttp.Create(
            "DE",
            customerId.ToString(),
            Guid.NewGuid().ToString(),
            BookingHttp.CreateBody(UsItemId, start, start.AddHours(2))));

        Assert.Equal(HttpStatusCode.NotFound, wrongMarket.StatusCode);

        using var wrongMarketBody = await BookingHttp.ReadJsonAsync(wrongMarket);

        Assert.Equal(BookingErrors.ItemNotFound, BookingHttp.Code(wrongMarketBody));

        // Catalog 404'ü hiçbir yan etki bırakmaz: hold/ödeme çağrılmadı, satır yok.
        Assert.Equal(0, availability.CreateHoldCalls);
        Assert.Equal(0, payment.AuthorizeCalls);

        await using (var db = fixture.CreateDbContext())
        {
            Assert.False(await db.Bookings.AnyAsync(candidate => candidate.CustomerId == customerId));
        }

        // Pozitif kontrol: aynı gerçek Catalog, DE ürünü → fiyat + vendorId gerçekten okunur.
        using var positive = await client.SendAsync(BookingHttp.Create(
            "DE",
            Guid.NewGuid().ToString(),
            Guid.NewGuid().ToString(),
            BookingHttp.CreateBody(DeItemId, start, start.AddHours(2))));

        Assert.Equal(HttpStatusCode.Created, positive.StatusCode);

        using var positiveBody = await BookingHttp.ReadJsonAsync(positive);

        Assert.Equal("Confirmed", BookingHttp.Status(positiveBody));
        Assert.Equal(45.00m, positiveBody.RootElement.GetProperty("total").GetProperty("amount").GetDecimal());
        Assert.Equal("EUR", positiveBody.RootElement.GetProperty("total").GetProperty("currency").GetString());

        var positiveId = BookingHttp.BookingId(positiveBody);

        await using var verifyDb = fixture.CreateDbContext();
        var stored = await verifyDb.Bookings.AsNoTracking().SingleAsync(candidate => candidate.Id == positiveId);
        Assert.Equal(DeItemId, stored.ItemId);
        Assert.Equal(Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"), stored.VendorId);
    }

    [Fact]
    public async Task AC_14_katalog_dusuk_503()
    {
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var customerId = Guid.NewGuid();
        var start = TimeProvider.System.GetUtcNow().AddDays(2);

        // Catalog:BaseUrl ölü port: Program'ın kaydettiği gerçek CatalogHttpClient ağ hatasını
        // CatalogUnavailableException'a çevirir (D-P3-4; 3 sn bütçesi kayıtta).
        using var factory = new BookingApiFactory(fixture.Database.ConnectionString)
            .WithPorts(availability: availability, payment: payment, catalogBaseUrl: "http://127.0.0.1:1");
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(BookingHttp.Create(
            "DE",
            customerId.ToString(),
            Guid.NewGuid().ToString(),
            BookingHttp.CreateBody(DeItemId, start, start.AddHours(2))));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);

        using var body = await BookingHttp.ReadJsonAsync(response);

        Assert.Equal(BookingErrors.CatalogUnavailable, BookingHttp.Code(body));
        Assert.Equal(0, availability.CreateHoldCalls);
        Assert.Equal(0, payment.AuthorizeCalls);

        await using var db = fixture.CreateDbContext();
        Assert.False(await db.Bookings.AnyAsync(candidate => candidate.CustomerId == customerId));
    }
}
