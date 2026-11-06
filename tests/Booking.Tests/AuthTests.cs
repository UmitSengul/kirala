using System.Net;
using Booking.Api.Auth;
using Booking.Api.Booking;
using Booking.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Booking.Tests;

/// <summary>
/// P6-A (D-P6-1…D-P6-4): Booking uçları Bearer JWT ister; kimlik yalnız token <c>sub</c>'ından gelir.
/// Test token'ları gerçek RS256 imzasıyla üretilir (D-P6-3), sahte handler yoktur.
/// </summary>
[Collection("booking-db")]
public class AuthTests(BookingFixture fixture)
{
    /// <summary>AC-1: üç uçta token yok → 401 auth.unauthenticated + WWW-Authenticate: Bearer.</summary>
    [Fact]
    public async Task AC_1_tokensiz_401()
    {
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var itemId = catalog.AddItem();
        var start = BookingFixture.Now.AddHours(1);

        using var factory = NewFactory(catalog, availability, payment);
        using var client = factory.CreateClient();

        var body = BookingHttp.CreateBody(itemId, start, start.AddHours(2));

        var requests = new[]
        {
            BookingHttp.CreateWithToken("DE", null, Guid.NewGuid().ToString(), body),
            BookingHttp.GetWithToken(Guid.NewGuid(), null),
            BookingHttp.CancelWithToken(Guid.NewGuid(), null),
            // Sınır değeri: "Bearer " boş token; kimlik doğrulama denenmedi.
            BookingHttp.CreateWithToken("DE", string.Empty, Guid.NewGuid().ToString(), body),
        };

        foreach (var request in requests)
        {
            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            Assert.Contains(response.Headers.WwwAuthenticate, header => header.Scheme == "Bearer");

            using var problem = await BookingHttp.ReadJsonAsync(response);

            Assert.Equal(AuthErrors.Unauthenticated, BookingHttp.Code(problem));
            Assert.False(string.IsNullOrWhiteSpace(
                problem.RootElement.GetProperty("traceId").GetString()));
        }
    }

    /// <summary>AC-2: imza, issuer, audience ve süre hatalarının dördü de 401 auth.invalid_token.</summary>
    [Fact]
    public async Task AC_2_gecersiz_token_401()
    {
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var itemId = catalog.AddItem();
        var subject = Guid.NewGuid().ToString();
        var start = BookingFixture.Now.AddHours(1);
        var body = BookingHttp.CreateBody(itemId, start, start.AddHours(2));

        using var factory = NewFactory(catalog, availability, payment);
        using var client = factory.CreateClient();

        var invalidTokens = new[]
        {
            TestTokens.CreateWithBadSignature(subject),
            TestTokens.CreateExpired(subject),
            TestTokens.CreateWithIssuer("http://other-issuer", subject),
            TestTokens.CreateWithAudience("other-audience", subject),
        };

        foreach (var token in invalidTokens)
        {
            using var response = await client.SendAsync(
                BookingHttp.CreateWithToken("DE", token, Guid.NewGuid().ToString(), body));

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

            using var problem = await BookingHttp.ReadJsonAsync(response);

            Assert.Equal(AuthErrors.InvalidToken, BookingHttp.Code(problem));
        }
    }

    /// <summary>AC-3: sub yok/boş/UUID değil → 401 auth.invalid_principal.</summary>
    [Fact]
    public async Task AC_3_sub_uuid_degil()
    {
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var itemId = catalog.AddItem();
        var start = BookingFixture.Now.AddHours(1);
        var body = BookingHttp.CreateBody(itemId, start, start.AddHours(2));

        using var factory = NewFactory(catalog, availability, payment);
        using var client = factory.CreateClient();

        var tokens = new[]
        {
            TestTokens.CreateWithoutSubject(),
            TestTokens.Create(string.Empty),
            TestTokens.Create("abc"),
        };

        foreach (var token in tokens)
        {
            using var response = await client.SendAsync(
                BookingHttp.CreateWithToken("DE", token, Guid.NewGuid().ToString(), body));

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

            using var problem = await BookingHttp.ReadJsonAsync(response);

            Assert.Equal(AuthErrors.InvalidPrincipal, BookingHttp.Code(problem));
        }
    }

    /// <summary>
    /// AC-4: customer rolü yoksa POST 403 auth.forbidden; aynı sub için GET/iptal sahiplikle çalışır
    /// (rol yalnız yazmada gerekir, D-P6-2).
    /// </summary>
    [Fact]
    public async Task AC_4_rol_yok_403()
    {
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var itemId = catalog.AddItem();
        var subject = Guid.NewGuid();
        var start = BookingFixture.Now.AddHours(1);
        var body = BookingHttp.CreateBody(itemId, start, start.AddHours(2));

        using var factory = NewFactory(catalog, availability, payment);
        using var client = factory.CreateClient();

        using var create = await client.SendAsync(
            BookingHttp.CreateWithToken("DE", TestTokens.Create(subject.ToString()), Guid.NewGuid().ToString(), body));

        Assert.Equal(HttpStatusCode.Created, create.StatusCode);

        using var created = await BookingHttp.ReadJsonAsync(create);
        var bookingId = BookingHttp.BookingId(created);

        var rolelessTokens = new[]
        {
            TestTokens.CreateWithRoles(subject.ToString()),
            TestTokens.CreateWithRoles(subject.ToString(), "support"),
            TestTokens.CreateWithRoles(subject.ToString(), "admin"),
        };

        foreach (var token in rolelessTokens)
        {
            using var forbidden = await client.SendAsync(
                BookingHttp.CreateWithToken("DE", token, Guid.NewGuid().ToString(), body));

            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
            Assert.Equal("application/problem+json", forbidden.Content.Headers.ContentType?.MediaType);

            using var problem = await BookingHttp.ReadJsonAsync(forbidden);

            Assert.Equal(AuthErrors.Forbidden, BookingHttp.Code(problem));

            // GET/iptal rol istemez; aynı sub sahibi olduğu için çalışır.
            using var get = await client.SendAsync(BookingHttp.GetWithToken(bookingId, token));

            Assert.Equal(HttpStatusCode.OK, get.StatusCode);

            using var cancel = await client.SendAsync(BookingHttp.CancelWithToken(bookingId, token));

            Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);

            using var cancelled = await BookingHttp.ReadJsonAsync(cancel);

            Assert.Equal("Cancelled", BookingHttp.Status(cancelled));
        }
    }

    /// <summary>AC-5: X-Customer-Id yok sayılır; customer_id token sub'ı olur.</summary>
    [Fact]
    public async Task AC_5_baslik_yok_sayilir()
    {
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var itemId = catalog.AddItem();
        var subject = Guid.NewGuid();
        var spoofed = Guid.NewGuid();
        var start = BookingFixture.Now.AddHours(1);

        using var factory = NewFactory(catalog, availability, payment);
        using var client = factory.CreateClient();

        using var request = BookingHttp.Create(
            "DE",
            subject.ToString(),
            Guid.NewGuid().ToString(),
            BookingHttp.CreateBody(itemId, start, start.AddHours(2)));

        request.Headers.TryAddWithoutValidation("X-Customer-Id", spoofed.ToString());

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var created = await BookingHttp.ReadJsonAsync(response);
        var bookingId = BookingHttp.BookingId(created);

        await using var db = fixture.CreateDbContext();
        var stored = await db.Bookings.AsNoTracking().SingleAsync(candidate => candidate.Id == bookingId);

        Assert.Equal(subject, stored.CustomerId);
        Assert.NotEqual(spoofed, stored.CustomerId);
    }

    /// <summary>AC-6: A'nın rezervasyonu B için detayda ve iptalde 404 (varlık sızdırmaz).</summary>
    [Fact]
    public async Task AC_6_baska_musteri_404()
    {
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var itemId = catalog.AddItem();
        var owner = Guid.NewGuid();
        var stranger = Guid.NewGuid();
        var start = BookingFixture.Now.AddHours(1);

        using var factory = NewFactory(catalog, availability, payment);
        using var client = factory.CreateClient();

        using var create = await client.SendAsync(BookingHttp.Create(
            "DE",
            owner.ToString(),
            Guid.NewGuid().ToString(),
            BookingHttp.CreateBody(itemId, start, start.AddHours(2))));

        Assert.Equal(HttpStatusCode.Created, create.StatusCode);

        using var created = await BookingHttp.ReadJsonAsync(create);
        var bookingId = BookingHttp.BookingId(created);

        using var strangerGet = await client.SendAsync(BookingHttp.Get(bookingId, stranger.ToString()));

        Assert.Equal(HttpStatusCode.NotFound, strangerGet.StatusCode);

        using var strangerGetBody = await BookingHttp.ReadJsonAsync(strangerGet);
        Assert.Equal(BookingErrors.BookingNotFound, BookingHttp.Code(strangerGetBody));

        using var strangerCancel = await client.SendAsync(BookingHttp.Cancel(bookingId, stranger.ToString()));

        Assert.Equal(HttpStatusCode.NotFound, strangerCancel.StatusCode);

        using var strangerCancelBody = await BookingHttp.ReadJsonAsync(strangerCancel);
        Assert.Equal(BookingErrors.BookingNotFound, BookingHttp.Code(strangerCancelBody));

        // Reddedilen iptal hold'a dokunmadı.
        Assert.Equal(0, availability.CancelReservationCalls);

        using var ownerGet = await client.SendAsync(BookingHttp.Get(bookingId, owner.ToString()));

        Assert.Equal(HttpStatusCode.OK, ownerGet.StatusCode);
    }

    /// <summary>
    /// AC-7: Idempotency-Key müşteri başına kapsanır: farklı sub → iki kayıt (201+201);
    /// aynı sub + aynı gövde → 200 + aynı id.
    /// </summary>
    [Fact]
    public async Task AC_7_idempotency_musteri_bazli()
    {
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var itemA = catalog.AddItem();
        var itemB = catalog.AddItem();
        var subjectA = Guid.NewGuid();
        var subjectB = Guid.NewGuid();
        var key = Guid.NewGuid().ToString();
        var start = BookingFixture.Now.AddHours(1);
        var bodyA = BookingHttp.CreateBody(itemA, start, start.AddHours(2));
        var bodyB = BookingHttp.CreateBody(itemB, start, start.AddHours(2));

        using var factory = NewFactory(catalog, availability, payment);
        using var client = factory.CreateClient();

        using var first = await client.SendAsync(
            BookingHttp.CreateWithToken("DE", TestTokens.Create(subjectA.ToString()), key, bodyA));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        using var firstBody = await BookingHttp.ReadJsonAsync(first);
        var firstId = BookingHttp.BookingId(firstBody);

        using var otherCustomer = await client.SendAsync(
            BookingHttp.CreateWithToken("DE", TestTokens.Create(subjectB.ToString()), key, bodyB));

        Assert.Equal(HttpStatusCode.Created, otherCustomer.StatusCode);

        using var otherBody = await BookingHttp.ReadJsonAsync(otherCustomer);
        var otherId = BookingHttp.BookingId(otherBody);

        Assert.NotEqual(firstId, otherId);

        using var replay = await client.SendAsync(
            BookingHttp.CreateWithToken("DE", TestTokens.Create(subjectA.ToString()), key, bodyA));

        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);

        using var replayBody = await BookingHttp.ReadJsonAsync(replay);

        Assert.Equal(firstId, BookingHttp.BookingId(replayBody));
        Assert.Equal(2, catalog.Calls);
        Assert.Equal(2, payment.AuthorizeCalls);
    }

    /// <summary>AC-8: geçerli token + geçerli gövde akışı bozulmaz: 201, Confirmed, hold alınır.</summary>
    [Fact]
    public async Task AC_8_mutlu_yol()
    {
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var itemId = catalog.AddItem();
        var subject = Guid.NewGuid();
        var start = BookingFixture.Now.AddHours(1);
        var end = start.AddHours(2);

        using var factory = NewFactory(catalog, availability, payment);
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(BookingHttp.Create(
            "DE",
            subject.ToString(),
            Guid.NewGuid().ToString(),
            BookingHttp.CreateBody(itemId, start, end)));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var body = await BookingHttp.ReadJsonAsync(response);

        Assert.Equal("Confirmed", BookingHttp.Status(body));
        Assert.Equal(1, availability.CreateHoldCalls);
        Assert.False(availability.IsAvailable(itemId, start, end));

        await using var db = fixture.CreateDbContext();
        var bookingId = BookingHttp.BookingId(body);
        var stored = await db.Bookings.AsNoTracking().SingleAsync(candidate => candidate.Id == bookingId);

        Assert.Equal(subject, stored.CustomerId);
        Assert.NotNull(stored.HoldId);
    }

    /// <summary>
    /// D-P6-6 rev 3: iki issuer kabul edilir — iç adres (JWKS) ve dış adres (tarayıcı/smoke).
    /// Aynı realm'in imza anahtarları ortaktır; yalnız <c>iss</c> metni farklıdır.
    /// </summary>
    [Fact]
    public async Task AC_2_ikinci_issuer_kabul()
    {
        const string externalIssuer = "http://10.200.0.2:8081/realms/kirala";

        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var itemId = catalog.AddItem();
        var subject = Guid.NewGuid();
        var start = BookingFixture.Now.AddHours(1);

        using var factory = NewFactory(catalog, availability, payment)
            .WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Auth:Issuers:0"] = TestTokens.Issuer,
                    ["Auth:Issuers:1"] = externalIssuer,
                })));

        using var client = factory.CreateClient();
        using var response = await client.SendAsync(BookingHttp.CreateWithToken(
            "DE",
            TestTokens.CreateWithIssuer(externalIssuer, subject.ToString(), "customer"),
            Guid.NewGuid().ToString(),
            BookingHttp.CreateBody(itemId, start, start.AddHours(2))));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private WebApplicationFactory<Program> NewFactory(
        FakeCatalog catalog,
        FakeAvailability availability,
        FakePayment payment)
        => new BookingApiFactory(fixture.Database.ConnectionString)
            .WithPorts(catalog, availability, payment, fixture.CreateClock());
}
