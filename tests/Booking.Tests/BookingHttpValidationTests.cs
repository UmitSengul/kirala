using System.Net;
using Booking.Api.Booking;
using Booking.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Booking.Tests;

/// <summary>
/// AC-10: başlık doğrulaması ve **sabit doğrulama sırası**
/// (pazar → müşteri → idempotency → gövde → iş kuralı). Önceki adımın hatası sonrakini gizler.
/// </summary>
[Collection("booking-db")]
public class BookingHttpValidationTests(BookingFixture fixture)
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("XX")]
    public async Task AC_10_pazar_yok_veya_bilinmiyor_400(string? market)
    {
        using var factory = NewFactory();

        using var client = factory.CreateClient();
        using var response = await client.SendAsync(BookingHttp.Create(
            market,
            Guid.NewGuid().ToString(),
            Guid.NewGuid().ToString(),
            ValidBody()));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var body = await BookingHttp.ReadJsonAsync(response);

        Assert.Equal(
            market is null or "" ? BookingErrors.MarketRequired : BookingErrors.MarketUnknown,
            BookingHttp.Code(body));
        Assert.Equal(["market"], BookingHttp.ErrorFields(body));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-uuid")]
    public async Task AC_10_musteri_yok_veya_bozuk_400(string? customerId)
    {
        using var factory = NewFactory();

        using var client = factory.CreateClient();
        using var response = await client.SendAsync(BookingHttp.Create(
            "DE",
            customerId,
            Guid.NewGuid().ToString(),
            ValidBody()));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        using var body = await BookingHttp.ReadJsonAsync(response);

        Assert.Equal(BookingErrors.RequestInvalid, BookingHttp.Code(body));
        Assert.Equal(["customerId"], BookingHttp.ErrorFields(body));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-uuid")]
    public async Task AC_10_idempotency_yok_veya_bozuk_400(string? idempotencyKey)
    {
        using var factory = NewFactory();

        using var client = factory.CreateClient();
        using var response = await client.SendAsync(BookingHttp.Create(
            "DE",
            Guid.NewGuid().ToString(),
            idempotencyKey,
            ValidBody()));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        using var body = await BookingHttp.ReadJsonAsync(response);

        Assert.Equal(BookingErrors.RequestInvalid, BookingHttp.Code(body));
        Assert.Equal(["idempotencyKey"], BookingHttp.ErrorFields(body));
    }

    /// <summary>Pazar hatası varken müşteri hatası dönmez.</summary>
    [Fact]
    public async Task AC_10_sira_pazar_once()
    {
        using var factory = NewFactory();

        using var client = factory.CreateClient();
        using var response = await client.SendAsync(BookingHttp.Create(
            null,
            null,
            null,
            "{ not json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        using var body = await BookingHttp.ReadJsonAsync(response);

        Assert.Equal(BookingErrors.MarketRequired, BookingHttp.Code(body));
        Assert.Equal(["market"], BookingHttp.ErrorFields(body));
    }

    /// <summary>Müşteri hatası, idempotency/gövde hatalarından önce gelir.</summary>
    [Fact]
    public async Task AC_10_sira_musteri_idempotencyden_once()
    {
        using var factory = NewFactory();

        using var client = factory.CreateClient();
        using var response = await client.SendAsync(BookingHttp.Create(
            "DE",
            null,
            null,
            "{ not json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        using var body = await BookingHttp.ReadJsonAsync(response);

        Assert.Equal(BookingErrors.RequestInvalid, BookingHttp.Code(body));
        Assert.Equal(["customerId"], BookingHttp.ErrorFields(body));
    }

    /// <summary>Idempotency hatası, gövde hatasından önce gelir.</summary>
    [Fact]
    public async Task AC_10_sira_idempotency_govdeden_once()
    {
        using var factory = NewFactory();

        using var client = factory.CreateClient();
        using var response = await client.SendAsync(BookingHttp.Create(
            "DE",
            Guid.NewGuid().ToString(),
            null,
            "{ not json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        using var body = await BookingHttp.ReadJsonAsync(response);

        Assert.Equal(BookingErrors.RequestInvalid, BookingHttp.Code(body));
        Assert.Equal(["idempotencyKey"], BookingHttp.ErrorFields(body));
    }

    /// <summary>Gövde şekli hatası, iş kuralına (dönem) geçmeden 400 döner.</summary>
    [Fact]
    public async Task AC_10_sira_govde_is_kuralindan_once()
    {
        using var factory = NewFactory();

        using var client = factory.CreateClient();
        using var response = await client.SendAsync(BookingHttp.Create(
            "DE",
            Guid.NewGuid().ToString(),
            Guid.NewGuid().ToString(),
            "{}"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        using var body = await BookingHttp.ReadJsonAsync(response);

        Assert.Equal(BookingErrors.RequestInvalid, BookingHttp.Code(body));
        Assert.Equal(["itemId", "period"], BookingHttp.ErrorFields(body));
    }

    [Fact]
    public async Task AC_10_bozuk_govde_400()
    {
        using var factory = NewFactory();

        using var client = factory.CreateClient();
        using var response = await client.SendAsync(BookingHttp.Create(
            "DE",
            Guid.NewGuid().ToString(),
            Guid.NewGuid().ToString(),
            "{ not json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        using var body = await BookingHttp.ReadJsonAsync(response);

        Assert.Equal(BookingErrors.RequestInvalid, BookingHttp.Code(body));
        Assert.Equal(["body"], BookingHttp.ErrorFields(body));
    }

    /// <summary>Gövde doğru; dönem iş kuralı hatası <c>400 period.invalid</c> (paket §3 eşlemesi).</summary>
    [Fact]
    public async Task AC_10_donem_is_kurali_hatasi_400_period_invalid()
    {
        var start = TimeProvider.System.GetUtcNow().AddDays(2);

        using var factory = NewFactory();

        using var client = factory.CreateClient();
        using var response = await client.SendAsync(BookingHttp.Create(
            "DE",
            Guid.NewGuid().ToString(),
            Guid.NewGuid().ToString(),
            BookingHttp.CreateBody(Guid.NewGuid(), start, start)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        using var body = await BookingHttp.ReadJsonAsync(response);

        Assert.Equal(BookingErrors.PeriodInvalid, BookingHttp.Code(body));
    }

    [Fact]
    public async Task AC_10_gecmis_baslangic_400_period_in_past()
    {
        var start = TimeProvider.System.GetUtcNow().AddDays(-1);

        using var factory = NewFactory();

        using var client = factory.CreateClient();
        using var response = await client.SendAsync(BookingHttp.Create(
            "DE",
            Guid.NewGuid().ToString(),
            Guid.NewGuid().ToString(),
            BookingHttp.CreateBody(Guid.NewGuid(), start, start.AddHours(2))));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        using var body = await BookingHttp.ReadJsonAsync(response);

        Assert.Equal(BookingErrors.PeriodInPast, BookingHttp.Code(body));
    }

    private WebApplicationFactory<Program> NewFactory()
        => new BookingApiFactory(fixture.Database.ConnectionString)
            .WithPorts(new FakeCatalog(), new FakeAvailability(), new FakePayment());

    private static string ValidBody()
    {
        var start = TimeProvider.System.GetUtcNow().AddDays(2);

        return BookingHttp.CreateBody(Guid.NewGuid(), start, start.AddHours(2));
    }
}
