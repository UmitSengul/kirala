using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Settlement.Api.Domain;
using Settlement.Tests.Infrastructure;

namespace Settlement.Tests;

/// <summary>
/// AC-3/AC-4 (D-P27-4): talep doğrulama (0/negatif/3 ondalık/bakiye+0.01/tam bakiye/para birimi),
/// zorunlu <c>Idempotency-Key</c>, tek açık talep ve aynı anahtar davranışı (201 → 200 → 200,
/// farklı gövde 409 <c>idempotency.conflict</c>).
/// </summary>
public class PayoutRequestTests : PayoutApiTestBase
{
    private const string PayoutsPath = "/api/settlement/me/payouts";

    [Theory]
    [InlineData("""{"amount":0,"currency":"EUR"}""")]
    [InlineData("""{"amount":-1,"currency":"EUR"}""")]
    [InlineData("""{"amount":1.234,"currency":"EUR"}""")]
    [InlineData("""{"currency":"EUR"}""")]
    [InlineData("""{"amount":10}""")]
    [InlineData("""{"amount":10,"currency":"XYZ"}""")]
    [InlineData("""{"amount":10,"currency":"eur"}""")]
    public async Task AC_3_gecersiz_govde_400_request_invalid(string body)
    {
        var vendor = Guid.NewGuid();
        await SeedSaleAsync(vendor, 100m, "EUR");

        var response = await PostRawAsync(vendor, body, Guid.NewGuid().ToString("N"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("request.invalid", await ReadCodeAsync(response));
    }

    [Fact]
    public async Task AC_3_idempotency_anahtari_zorunlu_400()
    {
        var vendor = Guid.NewGuid();
        await SeedSaleAsync(vendor, 100m, "EUR");

        var missing = await PostAsync(
            PayoutsPath,
            VendorToken(vendor),
            new { amount = 10m, currency = "EUR" });
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal("request.invalid", await ReadCodeAsync(missing));

        var empty = await PostAsync(
            PayoutsPath,
            VendorToken(vendor),
            new { amount = 10m, currency = "EUR" },
            idempotencyKey: "   ");
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);

        var tooLong = await PostAsync(
            PayoutsPath,
            VendorToken(vendor),
            new { amount = 10m, currency = "EUR" },
            idempotencyKey: new string('k', 129));
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
    }

    [Fact]
    public async Task AC_3_bakiye_asimi_409_tam_bakiye_201()
    {
        var vendor = Guid.NewGuid();
        await SeedSaleAsync(vendor, 100m, "EUR");

        var over = await PostAsync(
            PayoutsPath,
            VendorToken(vendor),
            new { amount = 85.01m, currency = "EUR" },
            Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.Conflict, over.StatusCode);
        Assert.Equal("payout.insufficient_balance", await ReadCodeAsync(over));

        var exact = await PostAsync(
            PayoutsPath,
            VendorToken(vendor),
            new { amount = 85m, currency = "EUR" },
            Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.Created, exact.StatusCode);

        var payload = await exact.Content.ReadFromJsonAsync<JsonElement>();
        Assert.NotEqual(Guid.Empty, payload.GetProperty("id").GetGuid());
        Assert.Equal(vendor, payload.GetProperty("vendorId").GetGuid());
        Assert.Equal(85m, payload.GetProperty("amount").GetDecimal());
        Assert.Equal("EUR", payload.GetProperty("currency").GetString());
        Assert.Equal("requested", payload.GetProperty("status").GetString());
        Assert.NotEqual(
            default(DateTimeOffset),
            payload.GetProperty("requestedAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task AC_3_minimum_tutar_0_01_201()
    {
        var vendor = Guid.NewGuid();
        await SeedSaleAsync(vendor, 1m, "EUR");

        var response = await PostAsync(
            PayoutsPath,
            VendorToken(vendor),
            new { amount = 0.01m, currency = "EUR" },
            Guid.NewGuid().ToString("N"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task AC_3_bakiye_yokken_1e6_409()
    {
        var vendor = Guid.NewGuid();

        var response = await PostAsync(
            PayoutsPath,
            VendorToken(vendor),
            new { amount = 1_000_000m, currency = "EUR" },
            Guid.NewGuid().ToString("N"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("payout.insufficient_balance", await ReadCodeAsync(response));
    }

    [Fact]
    public async Task AC_4_ayni_anahtar_ayni_govde_uc_kez_200_ayni_id()
    {
        var vendor = Guid.NewGuid();
        var key = Guid.NewGuid().ToString("N");
        await SeedSaleAsync(vendor, 100m, "EUR");

        var first = await PostAsync(
            PayoutsPath,
            VendorToken(vendor),
            new { amount = 10m, currency = "EUR" },
            key);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var firstId = (await first.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id")
            .GetGuid();

        var second = await PostAsync(
            PayoutsPath,
            VendorToken(vendor),
            new { amount = 10m, currency = "EUR" },
            key);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);

        var third = await PostAsync(
            PayoutsPath,
            VendorToken(vendor),
            new { amount = 10m, currency = "EUR" },
            key);
        Assert.Equal(HttpStatusCode.OK, third.StatusCode);

        var secondId = (await second.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id")
            .GetGuid();
        var thirdId = (await third.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id")
            .GetGuid();

        Assert.Equal(firstId, secondId);
        Assert.Equal(firstId, thirdId);

        await using var db = Database.CreateDbContext();
        Assert.Equal(1, await db.PayoutRequests.CountAsync());
    }

    [Fact]
    public async Task AC_4_ayni_anahtar_farkli_govde_409_idempotency_conflict()
    {
        var vendor = Guid.NewGuid();
        var key = Guid.NewGuid().ToString("N");
        await SeedSaleAsync(vendor, 100m, "EUR");

        var first = await PostAsync(
            PayoutsPath,
            VendorToken(vendor),
            new { amount = 10m, currency = "EUR" },
            key);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        var differentAmount = await PostAsync(
            PayoutsPath,
            VendorToken(vendor),
            new { amount = 11m, currency = "EUR" },
            key);
        Assert.Equal(HttpStatusCode.Conflict, differentAmount.StatusCode);
        Assert.Equal("idempotency.conflict", await ReadCodeAsync(differentAmount));

        var differentCurrency = await PostAsync(
            PayoutsPath,
            VendorToken(vendor),
            new { amount = 10m, currency = "USD" },
            key);
        Assert.Equal(HttpStatusCode.Conflict, differentCurrency.StatusCode);
        Assert.Equal("idempotency.conflict", await ReadCodeAsync(differentCurrency));
    }

    [Fact]
    public async Task AC_4_acik_talep_varken_ikinci_talep_409_already_requested()
    {
        var vendor = Guid.NewGuid();
        await SeedSaleAsync(vendor, 100m, "EUR");

        var first = await PostAsync(
            PayoutsPath,
            VendorToken(vendor),
            new { amount = 10m, currency = "EUR" },
            Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        var second = await PostAsync(
            PayoutsPath,
            VendorToken(vendor),
            new { amount = 10m, currency = "EUR" },
            Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("payout.already_requested", await ReadCodeAsync(second));
    }

    [Fact]
    public async Task AC_4_rejected_sonrasi_yeniden_talep_201()
    {
        var vendor = Guid.NewGuid();
        await SeedSaleAsync(vendor, 100m, "EUR");
        var firstId = await CreatePayoutAsync(vendor, 30m, "EUR");

        var rejected = await PostAsync(
            $"/api/settlement/payouts/{firstId}/rejected",
            AdminToken(),
            new { note = "test" });
        Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);

        var again = await PostAsync(
            PayoutsPath,
            VendorToken(vendor),
            new { amount = 20m, currency = "EUR" },
            Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.Created, again.StatusCode);

        var summary = await GetAsync("/api/settlement/me/summary", VendorToken(vendor));
        var payload = await summary.Content.ReadFromJsonAsync<JsonElement>();
        var eur = Assert.Single(payload.GetProperty("currencies").EnumerateArray());
        Assert.Equal(65m, eur.GetProperty("availableAmount").GetDecimal());
    }

    [Fact]
    public async Task AC_4_paid_sonrasi_yeniden_talep_201_ve_bakiye_kalici_duser()
    {
        var vendor = Guid.NewGuid();
        await SeedSaleAsync(vendor, 100m, "EUR");
        var firstId = await CreatePayoutAsync(vendor, 30m, "EUR");

        var paid = await PostAsync(
            $"/api/settlement/payouts/{firstId}/paid",
            AdminToken());
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);

        var again = await PostAsync(
            PayoutsPath,
            VendorToken(vendor),
            new { amount = 20m, currency = "EUR" },
            Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.Created, again.StatusCode);

        var summary = await GetAsync("/api/settlement/me/summary", VendorToken(vendor));
        var payload = await summary.Content.ReadFromJsonAsync<JsonElement>();
        var eur = Assert.Single(payload.GetProperty("currencies").EnumerateArray());
        Assert.Equal(35m, eur.GetProperty("availableAmount").GetDecimal());
    }

    [Fact]
    public async Task AC_3_iki_para_birimi_ayri_bakiye_ve_ayri_talep()
    {
        var vendor = Guid.NewGuid();
        await SeedSaleAsync(vendor, 100m, "EUR");
        await SeedSaleAsync(vendor, 50m, "USD", DateTimeOffset.UnixEpoch.AddHours(2));

        var eur = await PostAsync(
            PayoutsPath,
            VendorToken(vendor),
            new { amount = 85m, currency = "EUR" },
            Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.Created, eur.StatusCode);

        var usd = await PostAsync(
            PayoutsPath,
            VendorToken(vendor),
            new { amount = 42.50m, currency = "USD" },
            Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.Created, usd.StatusCode);

        var summary = await GetAsync("/api/settlement/me/summary", VendorToken(vendor));
        var payload = await summary.Content.ReadFromJsonAsync<JsonElement>();

        var currencies = payload.GetProperty("currencies").EnumerateArray().ToList();
        Assert.Equal(
            0m,
            currencies.Single(item => item.GetProperty("currency").GetString() == "EUR")
                .GetProperty("availableAmount")
                .GetDecimal());
        Assert.Equal(
            0m,
            currencies.Single(item => item.GetProperty("currency").GetString() == "USD")
                .GetProperty("availableAmount")
                .GetDecimal());
        Assert.Equal(2, payload.GetProperty("openPayouts").GetArrayLength());
    }

    private async Task<Guid> CreatePayoutAsync(Guid vendor, decimal amount, string currency)
    {
        var response = await PostAsync(
            PayoutsPath,
            VendorToken(vendor),
            new { amount, currency },
            Guid.NewGuid().ToString("N"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id")
            .GetGuid();
    }

    private async Task<HttpResponseMessage> PostRawAsync(
        Guid vendor,
        string body,
        string idempotencyKey)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, PayoutsPath)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };

        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            VendorToken(vendor));
        request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);

        return await Client.SendAsync(request);
    }
}
