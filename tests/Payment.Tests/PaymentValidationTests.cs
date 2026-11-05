using System.Globalization;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Payment.Api.Payments;
using Payment.Tests.Infrastructure;

namespace Payment.Tests;

/// <summary>AC-9, AC-10: para kuralları, sınır değerler ve idempotency anahtarı doğrulaması.</summary>
[Collection("payment-db")]
public class PaymentValidationTests(PaymentFixture fixture)
{
    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("-0.01")]
    [InlineData("0.001")]
    public async Task AC_9_para_kurallari(string amountText)
    {
        using var factory = fixture.CreateFactory();
        using var client = factory.CreateClient();

        var response = await AuthorizeAsync(
            client,
            decimal.Parse(amountText, CultureInfo.InvariantCulture),
            "EUR");

        Assert.Equal(HttpStatusCode.BadRequest, response.Status);
        Assert.Equal("amount.invalid", PaymentHttp.Code(response.Body));
    }

    [Theory]
    [InlineData("GBP")]
    [InlineData("XYZ")]
    [InlineData("US")]
    public async Task AC_9_desteklenmeyen_para_birimi(string currency)
    {
        using var factory = fixture.CreateFactory();
        using var client = factory.CreateClient();

        var response = await AuthorizeAsync(client, 45.00m, currency);

        Assert.Equal(HttpStatusCode.BadRequest, response.Status);
        Assert.Equal("currency.unsupported", PaymentHttp.Code(response.Body));
    }

    [Theory]
    [InlineData("0.01")]
    [InlineData("9999999.99")]
    public async Task AC_10_tutar_sinirlari_kabul(string amountText)
    {
        using var factory = fixture.CreateFactory();
        using var client = factory.CreateClient();

        var amount = decimal.Parse(amountText, CultureInfo.InvariantCulture);
        var key = Guid.NewGuid();
        var response = await AuthorizeAsync(client, amount, "EUR", key);

        Assert.Equal(HttpStatusCode.Created, response.Status);
        Assert.Equal(amount, PaymentHttp.Amount(response.Body));

        await using var db = fixture.CreateDbContext();
        var stored = await db.Payments.AsNoTracking().SingleAsync(candidate => candidate.IdempotencyKey == key);

        Assert.Equal(amount, stored.Amount);
    }

    [Fact]
    public async Task AC_10_tutar_sinirlari_tavan_reddedilir()
    {
        using var factory = fixture.CreateFactory();
        using var client = factory.CreateClient();

        var response = await AuthorizeAsync(client, 10_000_000.00m, "EUR");

        Assert.Equal(HttpStatusCode.BadRequest, response.Status);
        Assert.Equal("amount.invalid", PaymentHttp.Code(response.Body));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-uuid")]
    public async Task AC_9_idempotency_anahtari_gecersiz(string? key)
    {
        using var factory = fixture.CreateFactory();
        using var client = factory.CreateClient();

        var response = await PaymentHttp.AuthorizeAsync(
            client,
            key,
            new
            {
                bookingId = Guid.NewGuid(),
                customerId = Guid.NewGuid(),
                amount = 45.00m,
                currency = "EUR",
            });

        Assert.Equal(HttpStatusCode.BadRequest, response.Status);
        Assert.Equal("request.invalid", PaymentHttp.Code(response.Body));
    }

    [Fact]
    public async Task AC_9_idempotency_anahtari_gecerli()
    {
        using var factory = fixture.CreateFactory();
        using var client = factory.CreateClient();

        var response = await AuthorizeAsync(
            client,
            45.00m,
            "EUR",
            Guid.NewGuid());

        Assert.Equal(HttpStatusCode.Created, response.Status);
    }

    private static Task<(HttpStatusCode Status, System.Text.Json.JsonElement Body)> AuthorizeAsync(
        HttpClient client,
        decimal amount,
        string currency,
        Guid? idempotencyKey = null)
        => PaymentHttp.AuthorizeAsync(
            client,
            (idempotencyKey ?? Guid.NewGuid()).ToString("D"),
            new
            {
                bookingId = Guid.NewGuid(),
                customerId = Guid.NewGuid(),
                amount,
                currency,
            });
}
