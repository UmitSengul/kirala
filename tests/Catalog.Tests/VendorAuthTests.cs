using System.Net;
using Catalog.Tests.Infrastructure;

namespace Catalog.Tests;

/// <summary>
/// P20-A / AC-2: Catalog satıcı uçları JWT ister. Token yok → 401, rol yok → 403, vendor → işlem.
/// Public GET'ler anonim kalır ve yanıt sözleşmesi değişmez.
/// </summary>
public class VendorAuthTests : IClassFixture<VendorFixture>
{
    private readonly VendorFixture _fixture;

    public VendorAuthTests(VendorFixture fixture) => _fixture = fixture;

    private static string VendorToken(Guid vendorId) =>
        TestTokens.CreateWithRoles(vendorId.ToString(), "vendor");

    private static string CustomerToken(Guid customerId) =>
        TestTokens.Create(customerId.ToString());

    [Fact]
    public async Task AC_2_tokensiz_post_401_auth_unauthenticated()
    {
        using var request = VendorHttp.Request(
            HttpMethod.Post,
            VendorHttp.ItemsPath,
            "DE",
            body: VendorHttp.ItemJson("Kamera", "45.00"));

        using var response = await _fixture.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var body = await VendorHttp.ReadJsonAsync(response);
        Assert.Equal("auth.unauthenticated", body.GetProperty("code").GetString());
        Assert.Equal(401, body.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task AC_2_tokensiz_liste_401_auth_unauthenticated()
    {
        using var request = VendorHttp.Request(HttpMethod.Get, VendorHttp.ItemsPath, "DE");
        using var response = await _fixture.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        var body = await VendorHttp.ReadJsonAsync(response);
        Assert.Equal("auth.unauthenticated", body.GetProperty("code").GetString());
    }

    [Fact]
    public async Task AC_2_customer_rolu_403_auth_forbidden()
    {
        using var request = VendorHttp.Request(
            HttpMethod.Post,
            VendorHttp.ItemsPath,
            "DE",
            CustomerToken(Guid.NewGuid()),
            VendorHttp.ItemJson("Kamera", "45.00"));

        using var response = await _fixture.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var body = await VendorHttp.ReadJsonAsync(response);
        Assert.Equal("auth.forbidden", body.GetProperty("code").GetString());
        Assert.Equal(403, body.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task AC_2_vendor_rolu_201_ve_200()
    {
        var vendorId = Guid.NewGuid();
        var token = VendorToken(vendorId);

        using var createRequest = VendorHttp.Request(
            HttpMethod.Post,
            VendorHttp.ItemsPath,
            "DE",
            token,
            VendorHttp.ItemJson("Satıcı Kamerası", "45.00"));
        using var createResponse = await _fixture.Client.SendAsync(createRequest);

        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        var created = await VendorHttp.ReadJsonAsync(createResponse);
        var itemId = created.GetProperty("id").GetGuid();

        using var updateRequest = VendorHttp.Request(
            HttpMethod.Put,
            $"{VendorHttp.ItemsPath}/{itemId}",
            "DE",
            token,
            VendorHttp.ItemJson("Satıcı Kamerası Pro", "55.00"));
        using var updateResponse = await _fixture.Client.SendAsync(updateRequest);

        Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);

        var updated = await VendorHttp.ReadJsonAsync(updateResponse);
        Assert.Equal("Satıcı Kamerası Pro", updated.GetProperty("title").GetString());
    }

    [Fact]
    public async Task AC_2_gecersiz_imza_401_auth_invalid_token()
    {
        using var request = VendorHttp.Request(
            HttpMethod.Post,
            VendorHttp.ItemsPath,
            "DE",
            TestTokens.CreateWithBadSignature(Guid.NewGuid().ToString(), "vendor"),
            VendorHttp.ItemJson("Kamera", "45.00"));

        using var response = await _fixture.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        var body = await VendorHttp.ReadJsonAsync(response);
        Assert.Equal("auth.invalid_token", body.GetProperty("code").GetString());
    }

    [Fact]
    public async Task AC_2_suresi_dolmus_token_401()
    {
        using var request = VendorHttp.Request(
            HttpMethod.Get,
            VendorHttp.ItemsPath,
            "DE",
            TestTokens.CreateExpired(Guid.NewGuid().ToString(), "vendor"));

        using var response = await _fixture.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task AC_2_public_get_anonim_kalir()
    {
        using var listRequest = VendorHttp.Request(HttpMethod.Get, "/api/items?pageSize=100", "DE");
        using var listResponse = await _fixture.Client.SendAsync(listRequest);

        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);

        using var detailRequest = VendorHttp.Request(
            HttpMethod.Get,
            "/api/items/11111111-1111-1111-1111-111111111101",
            "DE");
        using var detailResponse = await _fixture.Client.SendAsync(detailRequest);

        Assert.Equal(HttpStatusCode.OK, detailResponse.StatusCode);

        var detail = await VendorHttp.ReadJsonAsync(detailResponse);
        Assert.Equal("Kamera", detail.GetProperty("title").GetString());
        // Public şema değişmedi: satıcı alanları (market/updatedAt) sızmaz.
        Assert.False(detail.TryGetProperty("market", out _));
        Assert.False(detail.TryGetProperty("updatedAt", out _));
    }

    [Fact]
    public async Task AC_2_vendor_olmayan_token_listede_403()
    {
        using var request = VendorHttp.Request(
            HttpMethod.Get,
            VendorHttp.ItemsPath,
            "DE",
            TestTokens.CreateWithRoles(Guid.NewGuid().ToString(), "customer", "support"));

        using var response = await _fixture.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task AC_2_baska_audience_401()
    {
        using var request = VendorHttp.Request(
            HttpMethod.Get,
            VendorHttp.ItemsPath,
            "DE",
            TestTokens.CreateWithAudience("booking-api", Guid.NewGuid().ToString(), "vendor"));

        using var response = await _fixture.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>
    /// K2 auth konsolidasyonu: host artık birden çok audience'ı token katmanında kabul eder
    /// (<c>kirala-api</c>, <c>availability-api</c>, <c>payment-api</c>). Bu yüzden audience izolasyonu
    /// politika düzeyinde kanıtlanmalı: doğru rol ama <c>aud=availability-api</c> → 401 değil 403.
    /// (Token katmanı bu token'ı geçerli sayar; Vendor politikası <c>HasAudience(kirala-api)</c> reddeder.)
    /// </summary>
    [Fact]
    public async Task AC_2_availability_audience_403()
    {
        using var request = VendorHttp.Request(
            HttpMethod.Get,
            VendorHttp.ItemsPath,
            "DE",
            TestTokens.CreateWithAudience("availability-api", Guid.NewGuid().ToString(), "vendor"));

        using var response = await _fixture.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
