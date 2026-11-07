using System.Net;
using Catalog.Tests.Infrastructure;

namespace Catalog.Tests;

/// <summary>
/// P20-A / AC-4: satıcı gövdesi doğrulama sınırları. Her geçersiz durum RFC 7807 + <c>code</c> +
/// <c>errors</c> döner; geçerli sınır değerleri kabul edilir.
/// </summary>
public class VendorValidationTests : IClassFixture<VendorFixture>
{
    private readonly VendorFixture _fixture;

    public VendorValidationTests(VendorFixture fixture) => _fixture = fixture;

    private static string VendorToken(Guid vendorId) =>
        TestTokens.CreateWithRoles(vendorId.ToString(), "vendor");

    private async Task<(HttpStatusCode Status, System.Text.Json.JsonElement Body)> CreateAsync(
        string? market,
        string? body,
        Guid? vendorId = null)
    {
        using var request = VendorHttp.Request(
            HttpMethod.Post,
            VendorHttp.ItemsPath,
            market,
            VendorToken(vendorId ?? Guid.NewGuid()),
            body);
        using var response = await _fixture.Client.SendAsync(request);

        return (response.StatusCode, await VendorHttp.ReadJsonAsync(response));
    }

    [Theory]
    [InlineData(2, 400)]
    [InlineData(3, 201)]
    [InlineData(120, 201)]
    [InlineData(121, 400)]
    public async Task AC_4_title_uzunluk_sinirlari(int length, int expectedStatus)
    {
        var title = new string('a', length);
        var (status, body) = await CreateAsync("DE", VendorHttp.ItemJson(title, "10.00"));

        Assert.Equal(expectedStatus, (int)status);

        if (expectedStatus == 400)
        {
            Assert.Equal("request.invalid", body.GetProperty("code").GetString());
            VendorHttp.AssertFieldError(body, "title");
        }
    }

    [Fact]
    public async Task AC_4_title_bosluklardan_olusamaz()
    {
        var (status, body) = await CreateAsync("DE", VendorHttp.ItemJson("   ", "10.00"));

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("request.invalid", body.GetProperty("code").GetString());
        VendorHttp.AssertFieldError(body, "title");
    }

    [Theory]
    [InlineData("0", 400)]
    [InlineData("-1", 400)]
    [InlineData("0.01", 201)]
    [InlineData("1000000.00", 201)]
    [InlineData("1000000.01", 400)]
    [InlineData("1234.567", 400)]
    public async Task AC_4_amount_aralik_ve_ondalik_sinirlari(string amount, int expectedStatus)
    {
        var (status, body) = await CreateAsync("DE", VendorHttp.ItemJson("Kamera", amount));

        Assert.Equal(expectedStatus, (int)status);

        if (expectedStatus == 400)
        {
            Assert.Equal("request.invalid", body.GetProperty("code").GetString());
            VendorHttp.AssertFieldError(body, "amount");
        }
    }

    [Theory]
    [InlineData("DE", "EUR", 201)]
    [InlineData("DE", "USD", 400)]
    [InlineData("US", "USD", 201)]
    [InlineData("US", "EUR", 400)]
    [InlineData("TR", "TRY", 201)]
    [InlineData("TR", "USD", 400)]
    [InlineData("RU", "RUB", 201)]
    [InlineData("RU", "EUR", 400)]
    public async Task AC_4_currency_pazarla_eslesmeli(string market, string currency, int expectedStatus)
    {
        var (status, body) = await CreateAsync(market, VendorHttp.ItemJson("Kamera", "10.00", currency));

        Assert.Equal(expectedStatus, (int)status);

        if (expectedStatus == 400)
        {
            // D-P25-7: sessiz düzeltme yok; özel kod currency.mismatch.
            Assert.Equal("currency.mismatch", body.GetProperty("code").GetString());
            VendorHttp.AssertFieldError(body, "currency");
        }
    }

    [Theory]
    [InlineData("/items/de-camera.jpg", 201)]
    [InlineData("https://cdn.example/gear.jpg", 201)]
    [InlineData("http://cdn.example/gear.jpg", 400)]
    [InlineData("ftp://cdn.example/gear.jpg", 400)]
    [InlineData("items/de-camera.jpg", 400)]
    [InlineData("", 201)]
    public async Task AC_4_imageUrl_semasi(string imageUrl, int expectedStatus)
    {
        var (status, body) = await CreateAsync(
            "DE",
            VendorHttp.ItemJson("Kamera", "10.00", "EUR", imageUrl));

        Assert.Equal(expectedStatus, (int)status);

        if (expectedStatus == 400)
        {
            Assert.Equal("request.invalid", body.GetProperty("code").GetString());
            VendorHttp.AssertFieldError(body, "imageUrl");
        }
    }

    [Fact]
    public async Task AC_4_imageUrl_uc_yuz_karakter_kabul()
    {
        var imageUrl = "/" + new string('a', 299);
        Assert.Equal(300, imageUrl.Length);

        var (status, _) = await CreateAsync("DE", VendorHttp.ItemJson("Kamera", "10.00", "EUR", imageUrl));

        Assert.Equal(HttpStatusCode.Created, status);
    }

    [Fact]
    public async Task AC_4_imageUrl_uc_yuz_bir_karakter_reddedilir()
    {
        var imageUrl = "/" + new string('a', 300);
        Assert.Equal(301, imageUrl.Length);

        var (status, body) = await CreateAsync("DE", VendorHttp.ItemJson("Kamera", "10.00", "EUR", imageUrl));

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("request.invalid", body.GetProperty("code").GetString());
        VendorHttp.AssertFieldError(body, "imageUrl");
    }

    [Fact]
    public async Task AC_4_market_yok_ise_market_required()
    {
        var (status, body) = await CreateAsync(null, VendorHttp.ItemJson("Kamera", "10.00"));

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("market.required", body.GetProperty("code").GetString());
        VendorHttp.AssertFieldError(body, "market");
    }

    [Fact]
    public async Task AC_4_market_bos_ise_market_required()
    {
        var (status, body) = await CreateAsync(string.Empty, VendorHttp.ItemJson("Kamera", "10.00"));

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("market.required", body.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("XX")]
    [InlineData("DEUTSCHLAND")]
    [InlineData("D1")]
    public async Task AC_4_market_gecersiz_ise_market_unknown(string market)
    {
        var (status, body) = await CreateAsync(market, VendorHttp.ItemJson("Kamera", "10.00"));

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("market.unknown", body.GetProperty("code").GetString());
        VendorHttp.AssertFieldError(body, "market");
    }

    [Fact]
    public async Task AC_4_market_kucuk_harf_normalize_edilir()
    {
        var (status, _) = await CreateAsync("de", VendorHttp.ItemJson("Kamera", "10.00", "EUR"));

        Assert.Equal(HttpStatusCode.Created, status);
    }

    [Theory]
    [InlineData("{\"title\":\"Kamera\",")]
    [InlineData("")]
    [InlineData("null")]
    public async Task AC_4_bozuk_govde_request_invalid(string body)
    {
        var (status, problem) = await CreateAsync("DE", body);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("request.invalid", problem.GetProperty("code").GetString());
        VendorHttp.AssertFieldError(problem, "body");
    }

    [Fact]
    public async Task AC_4_govde_yok_ise_request_invalid()
    {
        var (status, problem) = await CreateAsync("DE", body: null);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("request.invalid", problem.GetProperty("code").GetString());
        VendorHttp.AssertFieldError(problem, "body");
    }

    [Fact]
    public async Task AC_4_eksik_alanlar_alan_bazinda_raporlanir()
    {
        var (status, body) = await CreateAsync("DE", "{\"amount\":10}");

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("request.invalid", body.GetProperty("code").GetString());
        VendorHttp.AssertFieldError(body, "title");
        VendorHttp.AssertFieldError(body, "currency");
    }

    [Fact]
    public async Task AC_4_title_trim_edilerek_saklanir()
    {
        var (status, body) = await CreateAsync("DE", VendorHttp.ItemJson("  Kamera  ", "10.00"));

        Assert.Equal(HttpStatusCode.Created, status);
        Assert.Equal("Kamera", body.GetProperty("title").GetString());
    }

    [Fact]
    public async Task AC_4_para_decimal_olarak_okunur_ve_kaydedilir()
    {
        var (status, body) = await CreateAsync("DE", VendorHttp.ItemJson("Kamera", "1234.56"));

        Assert.Equal(HttpStatusCode.Created, status);
        Assert.Equal(1234.56m, body.GetProperty("price").GetProperty("amount").GetDecimal());
    }
}
