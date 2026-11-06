using System.Net;
using System.Text.Json;
using Booking.Api.Booking;
using Booking.Tests.Infrastructure;
using BookingEntity = Booking.Api.Booking.Booking;

namespace Booking.Tests;

/// <summary>
/// P14 / AC-1…AC-4: <c>GET /api/bookings</c> yalnız çağıranın (<c>sub</c>) kayıtlarını yeniden
/// eskiye döndürür; <c>limit</c> sıkı doğrulanır (yoksa 50, 1…100), boş liste <c>[]</c>'dir.
/// </summary>
[Collection("booking-db")]
public class BookingsListTests(BookingFixture fixture)
{
    /// <summary>AC-1: token yok → 401 <c>auth.unauthenticated</c> (liste ucu da diğerleriyle aynı kapıda).</summary>
    [Fact]
    public async Task AC_1_tokensiz_liste_401()
    {
        using var factory = new BookingApiFactory(fixture.Database.ConnectionString);
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(ListRequest(customerId: null));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var problem = await BookingHttp.ReadJsonAsync(response);
        Assert.Equal("auth.unauthenticated", BookingHttp.Code(problem));
    }

    /// <summary>AC-2: A/B sahiplik — A yalnız kendi kaydını görür; B'nin kaydı A yanıtında yoktur.</summary>
    [Fact]
    public async Task AC_2_baska_musterinin_kaydi_donmez()
    {
        var clock = fixture.CreateClock();
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var customerA = Guid.NewGuid();
        var customerB = Guid.NewGuid();

        using var factory = new BookingApiFactory(fixture.Database.ConnectionString)
            .WithPorts(catalog, availability, payment, clock);
        using var client = factory.CreateClient();

        var bookingA = await CreateBookingAsync(client, customerA, catalog.AddItem("DE", 45.00m, "EUR"));
        var bookingB = await CreateBookingAsync(client, customerB, catalog.AddItem("DE", 30.00m, "EUR"));

        using var responseA = await client.SendAsync(ListRequest(customerA.ToString()));
        Assert.Equal(HttpStatusCode.OK, responseA.StatusCode);

        using var bodyA = await BookingHttp.ReadJsonAsync(responseA);
        var idsA = Ids(bodyA);

        Assert.Equal([bookingA], idsA);
        Assert.DoesNotContain(bookingB, idsA);

        // İç alanlar (customerId/holdId/paymentReference/idempotencyKey) liste yanıtına sızmaz.
        var row = bodyA.RootElement.EnumerateArray().Single();
        Assert.Equal(
            ["currency", "id", "itemId", "market", "period", "status", "total"],
            BookingHttp.PropertyNames(row));

        using var responseB = await client.SendAsync(ListRequest(customerB.ToString()));
        Assert.Equal(HttpStatusCode.OK, responseB.StatusCode);

        using var bodyB = await BookingHttp.ReadJsonAsync(responseB);
        var idsB = Ids(bodyB);

        Assert.Equal([bookingB], idsB);
        Assert.DoesNotContain(bookingA, idsB);
    }

    /// <summary>
    /// AC-3: yeniden eskiye sıralama; <c>limit=1</c> en yeni, <c>limit=100</c> üst sınır kabul,
    /// <c>limit=0/101/abc</c> → 400 <c>request.invalid</c>; limit yoksa varsayılan 50.
    /// Aynı <c>CreatedAt</c>'te <c>Id</c> azalan deterministik ikincil sıra.
    /// </summary>
    [Fact]
    public async Task AC_3_siralama_ve_limit_sinirlari()
    {
        var clock = fixture.CreateClock();
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var customerId = Guid.NewGuid();

        using var factory = new BookingApiFactory(fixture.Database.ConnectionString)
            .WithPorts(catalog, availability, payment, clock);
        using var client = factory.CreateClient();

        // İlk iki kayıt aynı CreatedAt'te (tie-break), üçüncü daha yeni.
        var first = await CreateBookingAsync(client, customerId, catalog.AddItem());
        var second = await CreateBookingAsync(client, customerId, catalog.AddItem());

        clock.Advance(TimeSpan.FromMinutes(1));
        var newest = await CreateBookingAsync(client, customerId, catalog.AddItem());

        using var newestOnly = await client.SendAsync(ListRequest(customerId.ToString(), "?limit=1"));
        Assert.Equal(HttpStatusCode.OK, newestOnly.StatusCode);

        using var newestBody = await BookingHttp.ReadJsonAsync(newestOnly);
        Assert.Equal([newest], Ids(newestBody));

        using var upperBound = await client.SendAsync(ListRequest(customerId.ToString(), "?limit=100"));
        Assert.Equal(HttpStatusCode.OK, upperBound.StatusCode);

        using var upperBody = await BookingHttp.ReadJsonAsync(upperBound);
        Assert.Equal(3, Ids(upperBody).Length);
        Assert.Equal(newest, Ids(upperBody)[0]);

        foreach (var invalid in new[] { "?limit=0", "?limit=101", "?limit=abc" })
        {
            using var response = await client.SendAsync(ListRequest(customerId.ToString(), invalid));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

            using var problem = await BookingHttp.ReadJsonAsync(response);

            Assert.Equal(BookingErrors.RequestInvalid, BookingHttp.Code(problem));
            Assert.Contains("limit", BookingHttp.ErrorFields(problem));
        }

        // Aynı CreatedAt + deterministik Id ikincil sırası (UUID son baytı hem .NET hem Postgres'te aynı yönde).
        var tieCustomer = Guid.NewGuid();
        var lowId = Guid.Parse("22222222-2222-2222-2222-222222222221");
        var highId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var tieCreatedAt = BookingFixture.Now.AddDays(-3);

        await using (var db = fixture.CreateDbContext())
        {
            db.Bookings.AddRange(
                StoredBooking(tieCustomer, lowId, tieCreatedAt),
                StoredBooking(tieCustomer, highId, tieCreatedAt));
            await db.SaveChangesAsync();
        }

        using var tieResponse = await client.SendAsync(ListRequest(tieCustomer.ToString()));
        Assert.Equal(HttpStatusCode.OK, tieResponse.StatusCode);

        using var tieBody = await BookingHttp.ReadJsonAsync(tieResponse);
        Assert.Equal([highId, lowId], Ids(tieBody));

        // Varsayılan 50: 60 eski kayıt eklenince limitsiz yanıt en yeni 50'yi döndürür.
        await using (var db = fixture.CreateDbContext())
        {
            for (var index = 0; index < 60; index++)
            {
                db.Bookings.Add(StoredBooking(
                    customerId,
                    Guid.NewGuid(),
                    BookingFixture.Now.AddDays(-2).AddSeconds(index)));
            }

            await db.SaveChangesAsync();
        }

        using var defaultResponse = await client.SendAsync(ListRequest(customerId.ToString()));
        Assert.Equal(HttpStatusCode.OK, defaultResponse.StatusCode);

        using var defaultBody = await BookingHttp.ReadJsonAsync(defaultResponse);
        var defaultIds = Ids(defaultBody);

        Assert.Equal(50, defaultIds.Length);
        Assert.Equal([newest], defaultIds[..1]);
        Assert.Contains(first, defaultIds);
        Assert.Contains(second, defaultIds);
    }

    /// <summary>AC-4: hiç rezervasyonu olmayan kullanıcı → 200 <c>[]</c>.</summary>
    [Fact]
    public async Task AC_4_bos_liste_200_dizi()
    {
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();

        using var factory = new BookingApiFactory(fixture.Database.ConnectionString)
            .WithPorts(catalog, availability, payment, fixture.CreateClock());
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(ListRequest(Guid.NewGuid().ToString()));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var body = await BookingHttp.ReadJsonAsync(response);

        Assert.Equal(JsonValueKind.Array, body.RootElement.ValueKind);
        Assert.Empty(body.RootElement.EnumerateArray());
    }

    private static HttpRequestMessage ListRequest(string? customerId, string? query = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"/api/bookings{query}");
        BookingHttp.AddBearer(request, customerId is null ? null : TestTokens.Create(customerId));
        return request;
    }

    private static async Task<Guid> CreateBookingAsync(HttpClient client, Guid customerId, Guid itemId)
    {
        var start = BookingFixture.Now.AddDays(3);

        using var response = await client.SendAsync(BookingHttp.Create(
            "DE",
            customerId.ToString(),
            Guid.NewGuid().ToString(),
            BookingHttp.CreateBody(itemId, start, start.AddHours(2))));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var body = await BookingHttp.ReadJsonAsync(response);
        return BookingHttp.BookingId(body);
    }

    private static Guid[] Ids(JsonDocument document)
        => document.RootElement
            .EnumerateArray()
            .Select(row => row.GetProperty("id").GetGuid())
            .ToArray();

    private static BookingEntity StoredBooking(
        Guid customerId,
        Guid id,
        DateTimeOffset createdAt) => new()
        {
            Id = id,
            CustomerId = customerId,
            ItemId = Guid.NewGuid(),
            VendorId = Guid.NewGuid(),
            Market = "DE",
            Currency = "EUR",
            DailyAmount = 45.00m,
            Days = 1,
            TotalAmount = 45.00m,
            PeriodStart = createdAt.AddDays(10),
            PeriodEnd = createdAt.AddDays(11),
            Status = BookingStatus.Confirmed,
            IdempotencyKey = Guid.NewGuid(),
            RequestHash = "list-test",
            CreatedAt = createdAt,
            UpdatedAt = createdAt,
        };
}
