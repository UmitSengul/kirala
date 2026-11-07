using System.Net;
using System.Text.Json;
using Catalog.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Tests;

/// <summary>
/// P20-A / AC-5 (D-P25-5): sahiplik ihlali 403 değil 404'tür; yabancı, var olmayan ve silinmiş id
/// aynı yanıtı verir, böylece ürünün varlığı sızdırılmaz.
/// </summary>
public class VendorOwnershipTests : IClassFixture<VendorFixture>
{
    private readonly VendorFixture _fixture;
    private readonly Guid _owner = Guid.NewGuid();
    private readonly Guid _stranger = Guid.NewGuid();

    public VendorOwnershipTests(VendorFixture fixture) => _fixture = fixture;

    private static string VendorToken(Guid vendorId) =>
        TestTokens.CreateWithRoles(vendorId.ToString(), "vendor");

    private async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(
        HttpMethod method,
        string path,
        string market,
        Guid vendorId,
        string? body = null)
    {
        using var request = VendorHttp.Request(method, path, market, VendorToken(vendorId), body);
        using var response = await _fixture.Client.SendAsync(request);

        if (response.StatusCode == HttpStatusCode.NoContent)
        {
            return (response.StatusCode, default);
        }

        return (response.StatusCode, await VendorHttp.ReadJsonAsync(response));
    }

    private async Task<Guid> CreateOwnedItemAsync()
    {
        var (status, body) = await SendAsync(
            HttpMethod.Post,
            VendorHttp.ItemsPath,
            "DE",
            _owner,
            VendorHttp.ItemJson("Sahipli Ürün", "20.00"));

        Assert.Equal(HttpStatusCode.Created, status);
        return body.GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task AC_5_yabanci_put_404_item_not_found()
    {
        var itemId = await CreateOwnedItemAsync();

        var (status, body) = await SendAsync(
            HttpMethod.Put,
            $"{VendorHttp.ItemsPath}/{itemId}",
            "DE",
            _stranger,
            VendorHttp.ItemJson("Ele Geçirildi", "1.00"));

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Equal("item.not_found", body.GetProperty("code").GetString());

        // Sahibin verisi değişmedi.
        await using var db = _fixture.Database.CreateDbContext();
        var stored = await db.Items.SingleAsync(item => item.Id == itemId);
        Assert.Equal("Sahipli Ürün", stored.Title);
        Assert.Equal(20.00m, stored.Amount);
    }

    [Fact]
    public async Task AC_5_yabanci_delete_404_ve_urun_silinmez()
    {
        var itemId = await CreateOwnedItemAsync();

        var (status, body) = await SendAsync(
            HttpMethod.Delete,
            $"{VendorHttp.ItemsPath}/{itemId}",
            "DE",
            _stranger);

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Equal("item.not_found", body.GetProperty("code").GetString());

        await using var db = _fixture.Database.CreateDbContext();
        var stored = await db.Items.SingleAsync(item => item.Id == itemId);
        Assert.Null(stored.DeletedAt);
    }

    [Fact]
    public async Task AC_5_var_olmayan_id_put_ve_delete_404()
    {
        var unknown = Guid.NewGuid();

        var (putStatus, putBody) = await SendAsync(
            HttpMethod.Put,
            $"{VendorHttp.ItemsPath}/{unknown}",
            "DE",
            _owner,
            VendorHttp.ItemJson("Kamera", "10.00"));
        Assert.Equal(HttpStatusCode.NotFound, putStatus);
        Assert.Equal("item.not_found", putBody.GetProperty("code").GetString());

        var (deleteStatus, deleteBody) = await SendAsync(
            HttpMethod.Delete,
            $"{VendorHttp.ItemsPath}/{unknown}",
            "DE",
            _owner);
        Assert.Equal(HttpStatusCode.NotFound, deleteStatus);
        Assert.Equal("item.not_found", deleteBody.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("11111111-1111-1111-1111")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task AC_5_gecersiz_id_formatlari_404(string id)
    {
        var (status, body) = await SendAsync(
            HttpMethod.Delete,
            $"{VendorHttp.ItemsPath}/{id}",
            "DE",
            _owner);

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Equal("item.not_found", body.GetProperty("code").GetString());
    }

    [Fact]
    public async Task AC_5_baska_pazar_uzerinden_erisim_404()
    {
        var itemId = await CreateOwnedItemAsync();

        var (status, body) = await SendAsync(
            HttpMethod.Put,
            $"{VendorHttp.ItemsPath}/{itemId}",
            "US",
            _owner,
            VendorHttp.ItemJson("Kamera", "10.00", "USD"));

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Equal("item.not_found", body.GetProperty("code").GetString());
    }

    [Fact]
    public async Task AC_5_sahip_put_200_ve_delete_204()
    {
        var itemId = await CreateOwnedItemAsync();

        var (putStatus, putBody) = await SendAsync(
            HttpMethod.Put,
            $"{VendorHttp.ItemsPath}/{itemId}",
            "DE",
            _owner,
            VendorHttp.ItemJson("Güncel Ürün", "30.00"));
        Assert.Equal(HttpStatusCode.OK, putStatus);
        Assert.Equal("Güncel Ürün", putBody.GetProperty("title").GetString());

        var (deleteStatus, _) = await SendAsync(
            HttpMethod.Delete,
            $"{VendorHttp.ItemsPath}/{itemId}",
            "DE",
            _owner);
        Assert.Equal(HttpStatusCode.NoContent, deleteStatus);
    }

    [Fact]
    public async Task AC_5_silinmis_id_put_ve_delete_404()
    {
        var itemId = await CreateOwnedItemAsync();

        var (deleteStatus, _) = await SendAsync(
            HttpMethod.Delete,
            $"{VendorHttp.ItemsPath}/{itemId}",
            "DE",
            _owner);
        Assert.Equal(HttpStatusCode.NoContent, deleteStatus);

        var (putStatus, putBody) = await SendAsync(
            HttpMethod.Put,
            $"{VendorHttp.ItemsPath}/{itemId}",
            "DE",
            _owner,
            VendorHttp.ItemJson("Geri Getir", "1.00"));
        Assert.Equal(HttpStatusCode.NotFound, putStatus);
        Assert.Equal("item.not_found", putBody.GetProperty("code").GetString());

        var (secondDeleteStatus, secondDeleteBody) = await SendAsync(
            HttpMethod.Delete,
            $"{VendorHttp.ItemsPath}/{itemId}",
            "DE",
            _owner);
        Assert.Equal(HttpStatusCode.NotFound, secondDeleteStatus);
        Assert.Equal("item.not_found", secondDeleteBody.GetProperty("code").GetString());
    }

    [Fact]
    public async Task AC_5_iki_farkli_vendor_ayni_urunde_yalniz_sahip_yazar()
    {
        var itemId = await CreateOwnedItemAsync();

        var (strangerStatus, _) = await SendAsync(
            HttpMethod.Put,
            $"{VendorHttp.ItemsPath}/{itemId}",
            "DE",
            _stranger,
            VendorHttp.ItemJson("Yabancı", "1.00"));
        Assert.Equal(HttpStatusCode.NotFound, strangerStatus);

        var (ownerStatus, ownerBody) = await SendAsync(
            HttpMethod.Put,
            $"{VendorHttp.ItemsPath}/{itemId}",
            "DE",
            _owner,
            VendorHttp.ItemJson("Sahip", "25.00"));
        Assert.Equal(HttpStatusCode.OK, ownerStatus);
        Assert.Equal("Sahip", ownerBody.GetProperty("title").GetString());
    }

    [Fact]
    public async Task AC_5_sahiplik_kontrolu_dogrulamadan_once()
    {
        var itemId = await CreateOwnedItemAsync();

        // Yabancı, geçersiz gövdeyle denese de sahiplik kararı 404'tür (varlık sızdırılmaz).
        var (status, body) = await SendAsync(
            HttpMethod.Put,
            $"{VendorHttp.ItemsPath}/{itemId}",
            "DE",
            _stranger,
            "{\"title\":\"x\"}");

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Equal("item.not_found", body.GetProperty("code").GetString());
    }
}
