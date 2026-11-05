using System.Net;
using System.Text.Json;
using Catalog.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Catalog.Tests;

/// <summary>
/// Spec 0002 rev 4 — AC-13, AC-14. <c>vendorId</c> liste ve detayda aynı; pazar başına tek demo satıcı.
/// </summary>
public class VendorTests : IClassFixture<CatalogFixture>
{
    private const string MarketHeader = "X-Market";

    private static readonly Dictionary<string, Guid> MarketVendors = new(StringComparer.Ordinal)
    {
        ["DE"] = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"),
        ["US"] = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002"),
        ["TR"] = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000003"),
        ["RU"] = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000004"),
    };

    private readonly CatalogFixture _fixture;

    public VendorTests(CatalogFixture fixture) => _fixture = fixture;

    private async Task<JsonElement> GetListAsync(string market)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/items?pageSize=9");
        request.Headers.TryAddWithoutValidation(MarketHeader, market);

        using var response = await _fixture.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private async Task<JsonElement> GetDetailAsync(Guid id, string market)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/items/{id}");
        request.Headers.TryAddWithoutValidation(MarketHeader, market);

        using var response = await _fixture.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    [Theory]
    [InlineData("DE")]
    [InlineData("US")]
    [InlineData("TR")]
    [InlineData("RU")]
    public async Task AC_13_Every_Listed_Item_Has_A_NonEmpty_VendorId(string market)
    {
        var root = await GetListAsync(market);
        var items = root.GetProperty("items");

        Assert.Equal(9, items.GetArrayLength());

        foreach (var item in items.EnumerateArray())
        {
            var vendorId = item.GetProperty("vendorId").GetGuid();
            Assert.NotEqual(Guid.Empty, vendorId);
        }
    }

    [Theory]
    [InlineData("DE")]
    [InlineData("US")]
    [InlineData("TR")]
    [InlineData("RU")]
    public async Task AC_13_List_And_Detail_Return_The_Same_VendorId(string market)
    {
        var list = await GetListAsync(market);
        var listed = list.GetProperty("items")[0];

        var id = listed.GetProperty("id").GetGuid();
        var listVendorId = listed.GetProperty("vendorId").GetGuid();
        Assert.NotEqual(Guid.Empty, listVendorId);

        var detail = await GetDetailAsync(id, market);
        Assert.Equal(id, detail.GetProperty("id").GetGuid());
        Assert.Equal(listVendorId, detail.GetProperty("vendorId").GetGuid());
    }

    [Theory]
    [InlineData("DE", "aaaaaaaa-0000-0000-0000-000000000001")]
    [InlineData("US", "aaaaaaaa-0000-0000-0000-000000000002")]
    [InlineData("TR", "aaaaaaaa-0000-0000-0000-000000000003")]
    [InlineData("RU", "aaaaaaaa-0000-0000-0000-000000000004")]
    public async Task AC_14_All_Items_Of_A_Market_Use_That_Markets_Vendor(string market, string expectedVendorId)
    {
        var root = await GetListAsync(market);
        var items = root.GetProperty("items");
        var expected = Guid.Parse(expectedVendorId);

        Assert.Equal(9, items.GetArrayLength());
        Assert.All(items.EnumerateArray(), item =>
            Assert.Equal(expected, item.GetProperty("vendorId").GetGuid()));
    }

    [Fact]
    public async Task AC_14_Markets_Do_Not_Share_A_Vendor()
    {
        var vendorIds = new Dictionary<string, Guid>(StringComparer.Ordinal);

        foreach (var market in MarketVendors.Keys)
        {
            var root = await GetListAsync(market);
            var ids = root.GetProperty("items")
                .EnumerateArray()
                .Select(item => item.GetProperty("vendorId").GetGuid())
                .Distinct()
                .ToList();

            var vendorId = Assert.Single(ids);
            Assert.NotEqual(Guid.Empty, vendorId);
            vendorIds[market] = vendorId;
        }

        // DE/US açıkça farklı olmalı; dört pazarın tamamı ayrı satıcı kullanır.
        Assert.NotEqual(vendorIds["DE"], vendorIds["US"]);
        Assert.Equal(MarketVendors.Count, vendorIds.Values.Distinct().Count());
        foreach (var market in MarketVendors)
        {
            Assert.Equal(market.Value, vendorIds[market.Key]);
        }
    }

    [Fact]
    public async Task AC_14_Migration_Backfills_All_Thirty_Six_Seeded_Rows()
    {
        await using var db = _fixture.Database.CreateDbContext();

        var seededAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var seeded = await db.Items
            .AsNoTracking()
            .Where(item => item.CreatedAt == seededAt)
            .Select(item => new { item.Market, item.VendorId })
            .ToListAsync();

        Assert.Equal(36, seeded.Count);
        Assert.All(seeded, row => Assert.NotEqual(Guid.Empty, row.VendorId));

        foreach (var market in MarketVendors)
        {
            var rows = seeded.Where(row => row.Market == market.Key).ToList();
            Assert.Equal(9, rows.Count);
            Assert.All(rows, row => Assert.Equal(market.Value, row.VendorId));
        }
    }

    [Fact]
    public async Task AC_14_Vendor_Column_Is_NotNull_After_Backfill()
    {
        await using var connection = new NpgsqlConnection(_fixture.Database.ConnectionString);
        await connection.OpenAsync();

        await using var command = new NpgsqlCommand(
            """
            SELECT is_nullable
            FROM information_schema.columns
            WHERE table_schema = 'public' AND table_name = 'items' AND column_name = 'vendor_id'
            """,
            connection);

        Assert.Equal("NO", (string?)await command.ExecuteScalarAsync());
    }
}
