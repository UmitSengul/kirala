using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kirala.Auth;
using Settlement.Api.Domain;
using Settlement.Tests.Infrastructure;

namespace Settlement.Tests;

/// <summary>
/// AC-1 (D-P27-3): satıcı yalnız kendi <c>sub</c>'ının özetini/defterini görür; uç parametre
/// almaz. Tokensız 401, customer/admin 403, vendor 200. Başka satıcının toplamları sızmaz.
/// </summary>
public class SellerSummaryTests : PayoutApiTestBase
{
    [Fact]
    public async Task AC_1_satici_yalniz_kendi_ozetini_gorur()
    {
        var vendor = Guid.NewGuid();
        var other = Guid.NewGuid();
        await SeedSaleAsync(vendor, 100m, "EUR");
        await SeedSaleAsync(other, 500m, "EUR");
        await SeedPayoutAsync(other, 50m, "EUR", PayoutStatuses.Paid);

        var response = await GetAsync("/api/settlement/me/summary", VendorToken(vendor));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(vendor, payload.GetProperty("vendorId").GetGuid());

        var eur = Assert.Single(payload.GetProperty("currencies").EnumerateArray());
        Assert.Equal("EUR", eur.GetProperty("currency").GetString());
        Assert.Equal(100m, Money(eur, "grossSales"));
        Assert.Equal(15m, Money(eur, "commission"));
        Assert.Equal(85m, Money(eur, "netEarnings"));
        Assert.Equal(85m, Money(eur, "availableAmount"));
        Assert.Empty(payload.GetProperty("openPayouts").EnumerateArray());
    }

    [Fact]
    public async Task AC_1_satici_yalniz_kendi_defterini_gorur()
    {
        var vendor = Guid.NewGuid();
        var other = Guid.NewGuid();
        await SeedSaleAsync(vendor, 10m, "EUR", DateTimeOffset.UnixEpoch.AddHours(1));
        await SeedSaleAsync(vendor, 20m, "USD", DateTimeOffset.UnixEpoch.AddHours(2));
        await SeedSaleAsync(other, 30m, "EUR", DateTimeOffset.UnixEpoch.AddHours(3));

        var response = await GetAsync("/api/settlement/me/ledger", VendorToken(vendor));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(vendor, payload.GetProperty("vendorId").GetGuid());
        Assert.Equal(2, payload.GetProperty("total").GetInt32());
        Assert.Equal(2, payload.GetProperty("items").GetArrayLength());
        Assert.All(
            payload.GetProperty("items").EnumerateArray(),
            item => Assert.Equal(vendor, item.GetProperty("vendorId").GetGuid()));

        var eurOnly = await GetAsync("/api/settlement/me/ledger?currency=EUR", VendorToken(vendor));
        var eurPayload = await eurOnly.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, eurPayload.GetProperty("total").GetInt32());
        Assert.Equal(
            "EUR",
            eurPayload.GetProperty("items")[0].GetProperty("currency").GetString());
    }

    [Fact]
    public async Task AC_1_ledger_sayfalama_ve_sinirlar()
    {
        var vendor = Guid.NewGuid();
        await SeedSaleAsync(vendor, 10m, "EUR", DateTimeOffset.UnixEpoch.AddHours(1));

        var defaultPage = await GetAsync("/api/settlement/me/ledger", VendorToken(vendor));
        Assert.Equal(HttpStatusCode.OK, defaultPage.StatusCode);
        var defaultPayload = await defaultPage.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, defaultPayload.GetProperty("page").GetInt32());
        Assert.Equal(50, defaultPayload.GetProperty("pageSize").GetInt32());

        var maxPage = await GetAsync(
            "/api/settlement/me/ledger?page=1&pageSize=200",
            VendorToken(vendor));
        Assert.Equal(HttpStatusCode.OK, maxPage.StatusCode);

        var tooLarge = await GetAsync(
            "/api/settlement/me/ledger?pageSize=201",
            VendorToken(vendor));
        Assert.Equal(HttpStatusCode.BadRequest, tooLarge.StatusCode);
        Assert.Equal("request.invalid", await ReadCodeAsync(tooLarge));
    }

    [Fact]
    public async Task AC_1_tokensiz_401_auth_unauthenticated()
    {
        var response = await Client.GetAsync("/api/settlement/me/summary");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Bearer", response.Headers.WwwAuthenticate.ToString());
        Assert.Equal("auth.unauthenticated", await ReadCodeAsync(response));
    }

    [Theory]
    [InlineData("customer")]
    [InlineData("admin")]
    [InlineData("service")]
    public async Task AC_1_vendor_olmayan_403_auth_forbidden(string role)
    {
        var token = TestTokens.CreateWithRoles($"non-vendor-{role}@kirala.test", role);

        var response = await GetAsync("/api/settlement/me/summary", token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("auth.forbidden", await ReadCodeAsync(response));
    }

    [Fact]
    public async Task AC_1_admin_satici_ucunu_cagiramaz()
    {
        var response = await GetAsync("/api/settlement/me/ledger", AdminToken());

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("auth.forbidden", await ReadCodeAsync(response));
    }

    [Fact]
    public async Task AC_1_gecersiz_sub_403_auth_invalid_principal()
    {
        var token = TestTokens.CreateWithRoles("not-a-uuid", AuthRoles.Vendor);

        var response = await GetAsync("/api/settlement/me/summary", token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("auth.invalid_principal", await ReadCodeAsync(response));
    }

    [Fact]
    public async Task AC_1_acik_talep_ozette_ayrica_gorunur()
    {
        var vendor = Guid.NewGuid();
        var other = Guid.NewGuid();
        await SeedSaleAsync(vendor, 100m, "EUR");
        await SeedPayoutAsync(vendor, 30m, "EUR", PayoutStatuses.Requested);
        await SeedPayoutAsync(vendor, 10m, "EUR", PayoutStatuses.Rejected);
        await SeedPayoutAsync(other, 20m, "EUR", PayoutStatuses.Requested);

        var response = await GetAsync("/api/settlement/me/summary", VendorToken(vendor));
        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();

        var open = Assert.Single(payload.GetProperty("openPayouts").EnumerateArray());
        Assert.Equal(30m, Money(open, "amount"));
        Assert.Equal("EUR", open.GetProperty("currency").GetString());

        var eur = Assert.Single(payload.GetProperty("currencies").EnumerateArray());
        // Yalnız requested rezerve eder; rejected rezerv bırakmaz.
        Assert.Equal(55m, Money(eur, "availableAmount"));
    }
}
