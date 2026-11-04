using System.Net;
using System.Text.Json;
using Catalog.Api.Items;
using Catalog.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Tests;

/// <summary>Kalıcılık: API veriyi Postgres'ten okur, seed migration ile gelir.</summary>
public class PersistenceTests : IClassFixture<CatalogFixture>
{
    private const string MarketHeader = "X-Market";

    private readonly CatalogFixture _fixture;

    public PersistenceTests(CatalogFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task P_1_Migration_Seeds_Nine_Items()
    {
        Guid[] seededIds =
        [
            Guid.Parse("11111111-1111-1111-1111-111111111101"),
            Guid.Parse("11111111-1111-1111-1111-111111111102"),
            Guid.Parse("11111111-1111-1111-1111-111111111103"),
            Guid.Parse("22222222-2222-2222-2222-222222222201"),
            Guid.Parse("22222222-2222-2222-2222-222222222202"),
            Guid.Parse("33333333-3333-3333-3333-333333333301"),
            Guid.Parse("33333333-3333-3333-3333-333333333302"),
            Guid.Parse("44444444-4444-4444-4444-444444444401"),
            Guid.Parse("44444444-4444-4444-4444-444444444402"),
        ];

        await using var db = _fixture.Database.CreateDbContext();

        var storedIds = await db.Items.AsNoTracking().Select(item => item.Id).ToListAsync();

        // Testler bu veritabanına kendi kayıtlarını ekleyebilir; burada tohumun tamamı aranır.
        Assert.All(seededIds, id => Assert.Contains(id, storedIds));
        Assert.Equal(3, storedIds.Count(id => id.ToString().StartsWith("11111111", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task P_2_Api_Reads_Items_From_Database()
    {
        var id = Guid.Parse("33333333-3333-3333-3333-3333333333ff");

        await using (var db = _fixture.Database.CreateDbContext())
        {
            db.Items.Add(new Item
            {
                Id = id,
                Market = "TR",
                Title = "Kano",
                Amount = 1999.99m,
                Currency = "TRY",
                CreatedAt = DateTimeOffset.UnixEpoch,
            });

            await db.SaveChangesAsync();
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/items?pageSize=100");
        request.Headers.TryAddWithoutValidation(MarketHeader, "TR");

        using var response = await _fixture.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = body.RootElement;

        Assert.Equal(3, root.GetProperty("totalCount").GetInt32());

        var added = root.GetProperty("items")
            .EnumerateArray()
            .Single(item => item.GetProperty("id").GetGuid() == id);

        Assert.Equal("Kano", added.GetProperty("title").GetString());
        Assert.Equal(1999.99m, added.GetProperty("price").GetProperty("amount").GetDecimal());
        Assert.Equal("TRY", added.GetProperty("price").GetProperty("currency").GetString());
    }

    [Fact]
    public async Task P_3_Amount_Is_Stored_As_Numeric_18_2()
    {
        var id = Guid.NewGuid();

        await using (var db = _fixture.Database.CreateDbContext())
        {
            db.Items.Add(new Item
            {
                Id = id,
                Market = "US",
                Title = "Kürek",
                Amount = 0.01m,
                Currency = "USD",
                CreatedAt = DateTimeOffset.UnixEpoch,
            });

            await db.SaveChangesAsync();
        }

        await using var read = _fixture.Database.CreateDbContext();
        var stored = await read.Items.AsNoTracking().SingleAsync(item => item.Id == id);

        Assert.Equal(0.01m, stored.Amount);
        Assert.Equal("USD", stored.Currency);
    }

    [Fact]
    public async Task P_4_Seeded_Items_Have_Distinct_Card_Images()
    {
        await using var db = _fixture.Database.CreateDbContext();

        var imageUrls = await db.Items
            .AsNoTracking()
            .Select(item => item.ImageUrl)
            .ToListAsync();

        Assert.All(imageUrls, url => Assert.False(string.IsNullOrWhiteSpace(url)));
        Assert.All(imageUrls, url => Assert.StartsWith("/items/", url!));
        Assert.Equal(imageUrls.Count, imageUrls.Distinct().Count());
    }

    [Fact]
    public async Task P_5_Api_Returns_Image_Url()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/items");
        request.Headers.TryAddWithoutValidation(MarketHeader, "DE");

        using var response = await _fixture.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var items = body.RootElement.GetProperty("items");

        Assert.True(items.GetArrayLength() > 0);
        Assert.All(items.EnumerateArray(), item =>
        {
            var imageUrl = item.GetProperty("imageUrl").GetString();
            Assert.False(string.IsNullOrWhiteSpace(imageUrl));
            Assert.StartsWith("/items/", imageUrl!);
        });
    }
}
