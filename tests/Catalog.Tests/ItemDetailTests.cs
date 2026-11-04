using System.Net;
using System.Text.Json;
using Catalog.Tests.Infrastructure;

namespace Catalog.Tests;

/// <summary>Spec 0003 — ürün detayı. Pazar, sahiplik ve bulunamadı davranışı.</summary>
public class ItemDetailTests : IClassFixture<CatalogFixture>
{
    private const string MarketHeader = "X-Market";
    private const string DeCameraId = "11111111-1111-1111-1111-111111111101";

    private readonly CatalogFixture _fixture;

    public ItemDetailTests(CatalogFixture fixture) => _fixture = fixture;

    private Task<HttpResponseMessage> GetItemAsync(string id, string? market) =>
        GetPathAsync($"/api/items/{id}", market);

    private async Task<HttpResponseMessage> GetPathAsync(string path, string? market)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (market is not null)
        {
            request.Headers.TryAddWithoutValidation(MarketHeader, market);
        }

        return await _fixture.Client.SendAsync(request);
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    [Fact]
    public async Task AC_13_Detail_Returns_Item_For_Its_Market()
    {
        using var response = await GetItemAsync(DeCameraId, "DE");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);

        var root = await ReadAsync(response);

        Assert.Equal(Guid.Parse(DeCameraId), root.GetProperty("id").GetGuid());
        Assert.Equal("Kamera", root.GetProperty("title").GetString());

        var price = root.GetProperty("price");
        Assert.Equal(45.00m, price.GetProperty("amount").GetDecimal());
        Assert.Equal("EUR", price.GetProperty("currency").GetString());
        Assert.StartsWith("/items/", root.GetProperty("imageUrl").GetString()!);
    }

    [Fact]
    public async Task AC_14_Item_Of_Another_Market_Is_Not_Found()
    {
        using var response = await GetItemAsync(DeCameraId, "US");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        var root = await ReadAsync(response);
        Assert.Equal("item.not_found", root.GetProperty("code").GetString());
    }

    [Fact]
    public async Task AC_15_Unknown_Id_Returns_Problem_Json_Without_Stack_Trace()
    {
        using var response = await GetItemAsync(Guid.NewGuid().ToString(), "DE");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("stackTrace", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\n   at ", text, StringComparison.Ordinal);

        using var document = JsonDocument.Parse(text);
        var root = document.RootElement;

        Assert.Equal("item.not_found", root.GetProperty("code").GetString());
        Assert.Equal(404, root.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("title").GetString()));
    }

    [Theory]
    [InlineData(null, "market.required")]
    [InlineData("", "market.required")]
    [InlineData("XX", "market.unknown")]
    [InlineData("DEUTSCHLAND", "market.unknown")]
    public async Task AC_16_Detail_Requires_Valid_Market(string? market, string expectedCode)
    {
        using var response = await GetItemAsync(DeCameraId, market);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var root = await ReadAsync(response);
        Assert.Equal(expectedCode, root.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("11111111-1111-1111-1111")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task AC_17_Invalid_Id_Is_Not_Found(string id)
    {
        using var response = await GetItemAsync(id, "DE");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        var root = await ReadAsync(response);
        Assert.Equal("item.not_found", root.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("11111111-1111-1111-1111-111111111101")]
    [InlineData("{11111111-1111-1111-1111-111111111101}")]
    [InlineData("11111111111111111111111111111101")]
    public async Task AC_18_Guid_Formats_Are_Accepted(string id)
    {
        using var response = await GetItemAsync(id, "DE");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var root = await ReadAsync(response);
        Assert.Equal("Kamera", root.GetProperty("title").GetString());
    }
}
